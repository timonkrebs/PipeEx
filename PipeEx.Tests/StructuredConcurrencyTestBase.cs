using PipeEx;
using PipeEx.StructuredConcurrency;

namespace Consumer.Tests;

// What the tests of pipes and their stages share.
public abstract class StructuredConcurrencyTestBase
{
    protected static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    protected static StructuredTask<T> Pipe<T>(Task<T> source) => new(source, CancellationToken.None);

    protected static Task<int> Job() => Task.FromResult(1);

    protected static async Task<int> FailAsync(string message = "boom")
    {
        await Task.Yield();
        throw new InvalidOperationException(message);
    }

    protected static TaskCompletionSource<int> NewSource() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    protected static void End(TaskCompletionSource<int> source, TaskStatus outcome)
    {
        if (outcome == TaskStatus.RanToCompletion) source.SetResult(1);
        else if (outcome == TaskStatus.Faulted) source.SetException(new InvalidOperationException("boom"));
        else source.SetCanceled();
    }

    // Waits for all pipes together, so that a failing test does not wait for each of them in turn.
    protected static async Task AssertAllEnd(Case<Task>[] pipes, TaskStatus expected)
    {
        await Task.WhenAny(Task.WhenAll(pipes.Select(pipe => pipe.Value)), Task.Delay(Timeout));
        Assert.All(pipes, pipe =>
        {
            Assert.Equal(expected, pipe.Value.Status);
            if (expected == TaskStatus.Faulted)
                Assert.IsType<InvalidOperationException>(pipe.Value.Exception!.InnerException);
        });
    }

    protected static Task AssertAllEnd(IEnumerable<Case<StructuredTask<int>>> pipes, TaskStatus expected) =>
        AssertAllEnd([.. pipes.Select(pipe => pipe.Select(Task (pipe) => (Task<int>)pipe))], expected);

    protected static Task AssertAllEnd(Task[] pipes, TaskStatus expected) =>
        AssertAllEnd([.. pipes.Select(pipe => new Case<Task>(pipe, ""))], expected);

    protected static bool IsDisposed(StructuredTask pipe)
    {
        try
        {
            _ = pipe.CancellationTokenSource.Token;
            return false;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
    }

    // Adds a stage that calls job with the result of pipe. If its function takes the token of the pipe, job gets it too.
    protected delegate StructuredTask<int> Stage(StructuredTask<int> pipe, Func<int, CancellationToken, Task<int>> job);

    // Adds each of the stages to a pipe of its own.
    protected static Case<StructuredTask<int>>[] Add(IEnumerable<Case<Stage>> stages, Func<StructuredTask<int>> pipe, Func<int, CancellationToken, Task<int>>? job = null) =>
        [.. stages.Select(stage => stage.Select(add => add(pipe(), job ?? ((v, _) => Task.FromResult(v)))))];

    // Every overload of I and Let whose function has to wait for something.
    protected static readonly Case<Stage>[] StagesOnAPipe =
    [
        new((pipe, job) => pipe.I(v => job(v, default))),
        new((pipe, job) => pipe.I((v, ct) => job(v, ct))),
        new((pipe, job) => pipe.I(v => Pipe(job(v, default)))),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _) => job(v, default))),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _, ct) => job(v, ct))),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _) => Pipe(job(v, default)))),
        new((pipe, job) => pipe.Let(v => job(v, default)).I((_, value) => value)),
        new((pipe, job) => pipe.Let((v, ct) => job(v, ct)).I((_, value) => value)),
        new((pipe, job) => pipe.Let(v => Pipe(job(v, default))).I((_, value) => value)),
        // On a pipe that already has a Let value.
        new((pipe, job) => pipe.Let(() => Job()).I((v, _) => job(v, default))),
        new((pipe, job) => pipe.Let(() => Job()).I((v, _, ct) => job(v, ct))),
        new((pipe, job) => pipe.Let(() => Job()).I((v, _) => Pipe(job(v, default)))),
        new((pipe, job) => pipe.Let(() => Job()).Let(v => job(v, default)).I((_, _, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let((v, ct) => job(v, ct)).I((_, _, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let(v => Pipe(job(v, default))).I((_, _, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _) => job(v, default))),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _, ct) => job(v, ct))),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _) => Pipe(job(v, default)))),
    ];

    protected static readonly Case<Stage>[] StagesOnATask =
    [
        new((pipe, job) => 1.Let(() => AsTask(pipe)).I((_, v) => job(v, default))),
        new((pipe, job) => 1.Let(() => Job()).Let(() => AsTask(pipe)).I((_, _, v) => job(v, default))),
        new((pipe, job) => AsTask(pipe).I((int v) => job(v, default))),
        new((pipe, job) => AsTask(pipe).I((int v, CancellationToken ct) => job(v, ct))),
        new((pipe, job) => AsTask(pipe).I((int v) => Pipe(job(v, default)))),
        new((pipe, job) => AsTask(pipe.I(v => (v, 0))).I((v, _) => job(v, default))),
        new((pipe, job) => AsTask(pipe.I(v => (v, 0))).I((v, _, ct) => job(v, ct))),
        new((pipe, job) => AsTask(pipe.I(v => (v, 0))).I((v, _) => Pipe(job(v, default)))),
        new((pipe, job) => AsTask(pipe).Let(v => job(v, default)).I((_, value) => value)),
        new((pipe, job) => AsTask(pipe).Let((v, ct) => job(v, ct)).I((_, value) => value)),
        new((pipe, job) => AsTask(pipe).Let(v => Pipe(job(v, default))).I((_, value) => value)),
        // A task without a result has nothing to pass on.
        new((pipe, job) => ((Task)AsTask(pipe)).I(_ => job(1, default))),
        new((pipe, job) => ((Task)AsTask(pipe)).I((_, ct) => job(1, ct))),
        new((pipe, job) => ((Task)AsTask(pipe)).I(_ => Pipe(job(1, default)))),
        new((pipe, job) => ((Task)AsTask(pipe)).Let(_ => job(1, default)).I((_, value) => value)),
        new((pipe, job) => ((Task)AsTask(pipe)).Let((_, ct) => job(1, ct)).I((_, value) => value)),
        new((pipe, job) => ((Task)AsTask(pipe)).Let(_ => Pipe(job(1, default))).I((_, value) => value)),
        new((pipe, job) => new ValueTask(AsTask(pipe)).I(_ => job(1, default))),
        new((pipe, job) => new ValueTask(AsTask(pipe)).I((_, ct) => job(1, ct))),
        new((pipe, job) => new ValueTask(AsTask(pipe)).I(_ => Pipe(job(1, default)))),
        new((pipe, job) => new ValueTask(AsTask(pipe)).Let(_ => job(1, default)).I((_, value) => value)),
    ];

    protected static readonly Case<Stage>[] Stages = [.. StagesOnAPipe, .. StagesOnATask];

    // The same for functions that are not asynchronous.
    protected static readonly Case<Stage>[] SynchronousStages =
    [
        new((pipe, job) => pipe.I(v => Result(job(v, default)))),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _) => Result(job(v, default)))),
        new((pipe, job) => pipe.Let(() => Job()).I((v, _) => Result(job(v, default)))),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _) => Result(job(v, default)))),
        new((pipe, job) => AsTask(pipe).I((int v) => Result(job(v, default)))),
        new((pipe, job) => AsTask(pipe.I(v => (v, 0))).I((v, _) => Result(job(v, default)))),
        new((pipe, job) => ((Task)AsTask(pipe)).I(_ => Result(job(1, default)))),
        new((pipe, job) => new ValueTask(AsTask(pipe)).I(_ => Result(job(1, default)))),
    ];

    // These call their function right away: they start with a value, or their function does not take the result.
    protected static readonly Case<Stage>[] StagesThatDoNotWait =
    [
        new((_, job) => 1.I(v => job(v, default))),
        new((_, job) => 1.I((v, ct) => job(v, ct))),
        new((_, job) => 1.I(v => Pipe(job(v, default)))),
        new((_, job) => (1, 0).I((v, _) => job(v, default))),
        new((_, job) => (1, 0).I((v, _, ct) => job(v, ct))),
        new((_, job) => (1, 0).I((v, _) => Pipe(job(v, default)))),
        new((_, job) => 1.Let(v => job(v, default)).I((_, value) => value)),
        new((_, job) => 1.Let((v, ct) => job(v, ct)).I((_, value) => value)),
        new((_, job) => 1.Let(v => Pipe(job(v, default))).I((_, value) => value)),
        new((_, job) => 1.Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => pipe.Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => job(1, default)).I((_, _, value) => value)),
        new((pipe, job) => AsTask(pipe).Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => ((Task)AsTask(pipe)).Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => new ValueTask(AsTask(pipe)).Let(() => job(1, default)).I((_, value) => value)),
    ];

    private static Task<T> AsTask<T>(StructuredTask<T> pipe) => pipe;
    private static int Result(Task<int> job) => job.GetAwaiter().GetResult();

    // Every kind of Let. No stage takes the value.
    protected static Case<StructuredTask<int>>[] Lets(Func<Task<int>> job) =>
    [
        new(1.Let(() => job())),
        new(1.Let(_ => job())),
        new(1.Let((_, ct) => job())),
        new(1.Let(_ => Pipe(job()))),
        new(1.Let(_ => 2.Let(() => job()))),
        new(Job().Let(() => job())),
        new(Job().Let(_ => job())),
        new(Job().Let((_, ct) => job())),
        new(Job().Let(_ => Pipe(job()))),
        new(Pipe(Job()).Let(() => job())),
        new(Pipe(Job()).Let(_ => job())),
        new(Pipe(Job()).Let((_, ct) => job())),
        new(Pipe(Job()).Let(_ => Pipe(job()))),
        new(1.Let(() => Job()).Let(() => job())),
        new(1.Let(() => Job()).Let(_ => job())),
        new(1.Let(() => Job()).Let((_, ct) => job())),
        new(1.Let(() => Job()).Let(_ => Pipe(job()))),
    ];

    // Every kind of stage that has the pipe of its function as its result, because its overload is not made for
    // pipes: a generic method like Then hides the type of the function. All of them can be used several times.
    // Then they continue the same source, except the ones that start with a task.
    protected static Case<Func<Func<StructuredTask<int>>, StructuredTask<StructuredTask<int>>>>[] StagesWithAPipeAsResult()
    {
        static StructuredTask<TResult> ThenAfterTask<T, TResult>(Task<T> task, Func<T, TResult> func) => task.I(func);
        static StructuredTask<TResult> ThenAfterPlainTask<TResult>(Task task, Func<Task, TResult> func) => task.I(func);
        static StructuredTask<TResult> ThenAfterValueTask<TResult>(ValueTask task, Func<ValueTask, TResult> func) => task.I(func);
        static StructuredTask<TResult> Then<T, TResult>(StructuredTask<T> pipe, Func<T, TResult> func) => pipe.I(func);
        static StructuredTask<TResult> ThenPair<T1, T2, TResult>(StructuredTask<(T1, T2)> pipe, Func<T1, T2, TResult> func) => pipe.I(func);
        static StructuredTask<TResult> ThenWithValue<T, TValue, TResult>(StructuredDeferredTask<T, TValue> chain, Func<T, TValue, TResult> func) => chain.I(func);
        static StructuredTask<TResult> ThenWithValues<T, TValue1, TValue2, TResult>(StructuredDeferredTask<T, TValue1, TValue2> chain, Func<T, TValue1, TValue2, TResult> func) => chain.I(func);

        var pipe = Pipe(Job());
        var pair = Pipe(Task.FromResult((1, 2)));
        var chain = 1.Let(() => Job());
        var longChain = 1.Let(() => Job()).Let(() => Job());
        return
        [
            new(create => ThenAfterTask(Job(), _ => create())),
            new(create => ThenAfterPlainTask(Job(), _ => create())),
            new(create => ThenAfterValueTask(default, _ => create())),
            new(create => Then(pipe, _ => create())),
            new(create => ThenPair(pair, (_, _) => create())),
            new(create => ThenWithValue(chain, (_, _) => create())),
            new(create => ThenWithValues(longChain, (_, _, _) => create())),
        ];
    }
}
