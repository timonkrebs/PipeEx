using System.Collections.Concurrent;
using PipeEx;
using PipeEx.ConditionalExpressions;
using PipeEx.ResultChaining;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// The functions of the caller run where they would run after an await, for example on the UI thread. So they can change the UI,
// and code in an actor stays in it.
public class CallersContextTests : StructuredConcurrencyTestBase
{
    // Like a UI thread: runs what is posted to it, one after the other.
    private sealed class Context : SynchronizationContext
    {
        private readonly BlockingCollection<Action> posted = [];

        public Context() => new Thread(() =>
        {
            SetSynchronizationContext(this);
            foreach (var action in posted.GetConsumingEnumerable())
                action();
        }) { IsBackground = true }.Start();

        public override void Post(SendOrPostCallback callback, object? state) => posted.Add(() => callback(state));
    }

    // Waits until the context is free. So it ends after the caller has started to wait for it, and never if the caller blocks the context.
    // Then it leaves the context, like most library code.
    private static async Task<T> Load<T>(T value)
    {
        await Task.Yield();
        await Task.Delay(1).ConfigureAwait(false);
        return value;
    }

    private static Task AssertRunOnTheContext(int functions, Func<Action, Task[]> run)
    {
        return Run().WaitAsync(Timeout);

        async Task Run()
        {
            var context = new Context();
            var calls = 0;
            SynchronizationContext.SetSynchronizationContext(context);
            await Task.Yield();   // Goes on in the context.

            await Task.WhenAll(run(() =>
            {
                Assert.Same(context, SynchronizationContext.Current);
                calls++;
            }));
            Assert.Equal(functions, calls);
        }
    }

    [Fact]
    public Task StructuredConcurrency() => AssertRunOnTheContext(functions: Stages.Length + SynchronousStages.Length, here =>
    [
        .. Add(Stages, () => Pipe(Load(1)), (v, _) => { here(); return Load(v); }).Select(pipe => pipe.Value.AsTask()),
        .. Add(SynchronousStages, () => Pipe(Load(1)), (_, _) => { here(); return Job(); }).Select(pipe => pipe.Value.AsTask()),
    ]);

    [Fact]
    public Task ConfigureAwait_DecidesWhereTheCodeAfterItRuns()
    {
        return AssertRunOnTheContext(functions: 1, here => [Await(true, here), Await(false, () => Assert.Null(SynchronizationContext.Current))]);

        async Task Await(bool continueOnCapturedContext, Action next)
        {
            await Pipe(Load(1)).I(v => v).ConfigureAwait(continueOnCapturedContext);
            next();
        }
    }

    // An actor, for example in Orleans, uses a TaskScheduler instead.
    [Fact]
    public async Task ACustomTaskScheduler_IsKeptToo()
    {
        var actor = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;

        async Task<TaskScheduler> Run() => await 1.I(Load).I(_ => TaskScheduler.Current);

        Assert.Same(actor, await Task.Factory.StartNew(Run, default, TaskCreationOptions.None, actor).Unwrap());
    }

    [Fact]
    public Task ConditionalExpressions() => AssertRunOnTheContext(functions: 46, here =>
    [
        Load(1).If(_ => { here(); return true; }, _ => { here(); return 1; }, _ => 2),
        Load(1).If(_ => { here(); return true; }, _ => { here(); return Load(1); }, _ => Load(2)),
        Load(1).If(_ => { here(); return false; }, _ => Load(1), _ => { here(); return 2; }),
        Load(1).If(_ => { here(); return false; }, _ => 1, _ => { here(); return Load(2); }),
        Load(1).If(_ => { here(); return true; }, 1, 2),
        Load(1).If(_ => { here(); return true; }, _ => { here(); return 1; }).Else(2),
        Load(1).If(_ => { here(); return true; }, _ => { here(); return Load(1); }).Else(2),
        Load(1).If(_ => { here(); return false; }, 1).ElseIf(_ => { here(); return true; }, _ => { here(); return 2; }).Else(3),
        Load(1).If(_ => { here(); return false; }, 1).ElseIf(_ => { here(); return true; }, _ => { here(); return Load(2); }).Else(3),
        Load(1).If(_ => { here(); return false; }, 1).ElseIf(_ => { here(); return false; }, 2).Else(_ => { here(); return 3; }),
        Load(1).If(_ => { here(); return false; }, 1).ElseIf(_ => { here(); return false; }, _ => throw new TimeoutException()).Else(_ => { here(); return Load(3); }),
        Assert.ThrowsAsync<TimeoutException>(() => Load(1).If(_ => { here(); return false; }, 1).Else(_ => { here(); throw new TimeoutException(); })),
        Load(1).When(_ => { here(); return true; }, _ => here()),
        Load(1).When(_ => { here(); return true; }, _ => { here(); return Load(1); }),
        Load(1).When(_ => { here(); return true; }, _ => { here(); return new ValueTask(Load(1)); }),
        Load(1).When(_ => { here(); return false; }, _ => throw new TimeoutException()),
        Load(1).Guard(_ => { here(); return true; }, _ => here()).Guard(_ => { here(); return true; }, _ => { here(); return Load(1); }),
        Load(1).Guard(_ => { here(); return true; }, _ => { here(); return Load(1); }).Guard(_ => { here(); return false; }, _ => { }).Else(_ => here()),
        Load(1).Guard(_ => { here(); return false; }, _ => throw new TimeoutException()).Else(_ => { here(); return new ValueTask<int>(Load(1)); }),
        Load(1).Guard(_ => { here(); return true; }, _ => { }).Guard(_ => { here(); return false; }, _ => throw new TimeoutException()),
    ]);

    private static Task<Result<int, string>> Success(int value) => Load(value).ToSuccess<int, string>();
    private static Task<Result<int, string>> Failure(string failure) => Load(Result<int, string>.Failure(failure));

    [Fact]
    public Task ResultChaining() => AssertRunOnTheContext(functions: 34, here =>
    [
        Success(1).Then(v => { here(); return Result<int, string>.Success(v); }).Then(v => { here(); return Success(v); }),
        Success(1).Then(v => { here(); return Result<int, string>.Failure("a"); }, (v, failure) => { here(); return $"{failure} b"; }),
        Success(1).Then(v => { here(); return Result<int, string>.Failure("a"); }, (v, failure) => { here(); return Result<int, string>.Failure("b"); }),
        Success(1).Then(v => { here(); return Failure("a"); }, (v, failure) => { here(); return Failure("b"); }),
        Success(1).Then((v, ct) => { here(); return Failure("a"); }, (v, failure, ct) => { here(); return Failure("b"); }, default),
        Success(1).IfThen(v => { here(); return true; }, v => { here(); return "a"; }, (v, failure) => { here(); return "b"; }),
        Success(1).IfThen(v => { here(); return true; }, v => { here(); return Failure("a"); }, (v, failure) => { here(); return Failure("b"); }),
        Success(1).ThenForEach(
            v => { here(); return new[] { 1, 2 }; }, (v, item) => { here(); return item == 1 ? v : "a"; }, (v, failure) => { here(); return "b"; }),
        Success(1).ThenForEach(
            v => { here(); return new[] { 1, 2 }; }, (v, item) => { here(); return item == 1 ? Success(v) : Failure("a"); },
            (v, failure) => { here(); return Failure("b"); }),
        Success(1).ThenWaitForAll((v, results) => { here(); return v; }, v => { here(); return Success(1); }, v => { here(); return Success(2); }),
        Success(1).ThenWaitForFirst(v => { here(); return Success(v); }),
        Success(1).ThenWaitForFirst(default, true, (v, ct) => { here(); return Success(v); }),
        Success(1).ToResult(v => { here(); return $"{v}"; }).ToResult(v => { here(); return Load(v); }),
        Success(1).Match(v => { here(); return 1; }, failure => 2),
        Success(1).Match(v => { here(); return Load(1); }, failure => Load(2)),
        Success(1).Match(v => { here(); return (Task)Load(1); }, failure => Task.CompletedTask),
    ]);
}
