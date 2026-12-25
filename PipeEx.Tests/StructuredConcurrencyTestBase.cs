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
        AssertAllEnd([.. pipes.Select(pipe => pipe.Select(Task (pipe) => pipe.AsTask()))], expected);

    protected static Task AssertAllEnd(Task[] pipes, TaskStatus expected) =>
        AssertAllEnd([.. pipes.Select(pipe => new Case<Task>(pipe, ""))], expected);

    // Adds a stage that calls job with the result of pipe. If its function takes the token of the pipe, or returns a pipe itself,
    // job gets the token. Otherwise, the row contains "default".
    protected delegate StructuredTask<int> Stage(StructuredTask<int> pipe, Func<int, CancellationToken, Task<int>> job);

    // Adds each of the stages to a pipe of its own.
    protected static Case<StructuredTask<int>>[] Add(
        IEnumerable<Case<Stage>> stages, Func<StructuredTask<int>> pipe, Func<int, CancellationToken, Task<int>>? job = null) =>
        [.. stages.Select(stage => stage.Select(add => add(pipe(), job ?? ((v, _) => Task.FromResult(v)))))];

    // Every overload of I and Let that waits for the pipe or task before it, and for what its function returns. The functions on a
    // task ignore its result: these are the difficult ones, because they fit the task itself as well.
    protected static readonly Case<Stage>[] Stages =
    [
        new((pipe, job) => pipe.I(v => job(v, default))),
        new((pipe, job) => pipe.I(v => new ValueTask<int>(job(v, default)))),
        new((pipe, job) => pipe.I(v => v.I(job))),
        new((pipe, job) => pipe.I((v, ct) => job(v, ct))),
        new((pipe, job) => pipe.Let(v => job(v, default)).I((_, value) => value)),
        new((pipe, job) => pipe.Let(v => v.I(job)).I((_, value) => value)),
        new((pipe, job) => pipe.Let((v, ct) => job(v, ct)).I((_, value) => value)),
        new((pipe, job) => pipe.I(_ => job(1, default))),
        new((pipe, job) => pipe.I((_, ct) => job(1, ct))),
        new((pipe, job) => pipe.Let(_ => job(1, default)).I((_, value) => value)),
        new((pipe, job) => pipe.Let((_, ct) => job(1, ct)).I((_, value) => value)),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _) => job(v, default))),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _) => new ValueTask<int>(job(v, default)))),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _) => v.I(job))),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _, ct) => job(v, ct))),
        // On a pipe with Let values.
        new((pipe, job) => pipe.Let(() => Job()).I(_ => job(1, default))),
        new((pipe, job) => pipe.Let(() => Job()).I((v, _) => job(v, default))),
        new((pipe, job) => pipe.Let(() => Job()).I((v, _) => new ValueTask<int>(job(v, default)))),
        new((pipe, job) => pipe.Let(() => Job()).I((v, _) => v.I(job))),
        new((pipe, job) => pipe.Let(() => Job()).I((v, _, ct) => job(v, ct))),
        new((pipe, job) => pipe.Let(() => Job()).Let(v => job(v, default)).I((_, _, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let(v => v.I(job)).I((_, _, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let((v, ct) => job(v, ct)).I((_, _, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I(_ => job(1, default))),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _) => job(v, default))),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _) => new ValueTask<int>(job(v, default)))),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _) => v.I(job))),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _, ct) => job(v, ct))),
        // With explicit type arguments, a pipe fits a function that returns a Task as well.
        new((pipe, job) => pipe.I<int>(v => v.I(job))),
        new((pipe, job) => pipe.Let<int, int>(v => v.I(job)).I((_, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let<int, int, int>(v => v.I(job)).I((_, _, value) => value)),
        new((pipe, job) => pipe.AsTask().I<int, int>(_ => 1.I(job))),
        // The pipe itself is the result, because the function is asynchronous, or its type does not name the pipe.
        new((pipe, job) => pipe.I(async v => await Task.FromResult(v.I(job))).I(inner => Ended(inner))),
        new((pipe, job) => pipe.I(async (v, _) => await Task.FromResult(v.I(job))).I(inner => Ended(inner))),
        new((pipe, job) => Then(pipe, v => v.I(job)).I(inner => Ended(inner))),
        // On a task.
        new((pipe, job) => 1.Let(() => pipe.AsTask()).I((_, v) => job(v, default))),
        new((pipe, job) => 1.Let(() => Job()).Let(() => pipe.AsTask()).I((_, _, v) => job(v, default))),
        new((pipe, job) => pipe.AsTask().I(v => job(v, default))),
        new((pipe, job) => pipe.AsTask().I(_ => job(1, default))),
        new((pipe, job) => pipe.AsTask().I(_ => new ValueTask<int>(job(1, default)))),
        new((pipe, job) => pipe.AsTask().I(_ => 1.I(job))),
        new((pipe, job) => pipe.AsTask().I((_, ct) => job(1, ct))),
        new((pipe, job) => pipe.AsTask().Let(_ => job(1, default)).I((_, value) => value)),
        new((pipe, job) => pipe.AsTask().Let(_ => 1.I(job)).I((_, value) => value)),
        new((pipe, job) => pipe.AsTask().Let((_, ct) => job(1, ct)).I((_, value) => value)),
        new((pipe, job) => pipe.I(v => (v, 0)).AsTask().I((v, _) => job(v, default))),
        new((pipe, job) => pipe.I(v => (v, 0)).AsTask().I((v, _) => new ValueTask<int>(job(v, default)))),
        new((pipe, job) => pipe.I(v => (v, 0)).AsTask().I((v, _) => v.I(job))),
        new((pipe, job) => pipe.I(v => (v, 0)).AsTask().I((v, _, ct) => job(v, ct))),
        // On a ValueTask<T>.
        new((pipe, job) => ValueTask(pipe).I(v => job(v, default))),
        new((pipe, job) => ValueTask(pipe).I(_ => job(1, default))),
        new((pipe, job) => ValueTask(pipe).I(_ => new ValueTask<int>(job(1, default)))),
        new((pipe, job) => ValueTask(pipe).I(_ => 1.I(job))),
        new((pipe, job) => ValueTask(pipe).I((_, ct) => job(1, ct))),
        new((pipe, job) => ValueTask(pipe).Let(_ => job(1, default)).I((_, value) => value)),
        new((pipe, job) => ValueTask(pipe).Let(_ => 1.I(job)).I((_, value) => value)),
        new((pipe, job) => ValueTask(pipe).Let((_, ct) => job(1, ct)).I((_, value) => value)),
        new((pipe, job) => ValueTask(pipe.I(v => (v, 0))).I((v, _) => job(v, default))),
        new((pipe, job) => ValueTask(pipe.I(v => (v, 0))).I((v, _) => new ValueTask<int>(job(v, default)))),
        new((pipe, job) => ValueTask(pipe.I(v => (v, 0))).I((v, _) => v.I(job))),
        new((pipe, job) => ValueTask(pipe.I(v => (v, 0))).I((v, _, ct) => job(v, ct))),
        // On a task without a result.
        new((pipe, job) => ((Task)pipe.AsTask()).I(_ => job(1, default))),
        new((pipe, job) => ((Task)pipe.AsTask()).I(_ => new ValueTask<int>(job(1, default)))),
        new((pipe, job) => ((Task)pipe.AsTask()).I(_ => 1.I(job))),
        new((pipe, job) => ((Task)pipe.AsTask()).I((_, ct) => job(1, ct))),
        new((pipe, job) => ((Task)pipe.AsTask()).Let(_ => job(1, default)).I((_, value) => value)),
        new((pipe, job) => ((Task)pipe.AsTask()).Let(_ => 1.I(job)).I((_, value) => value)),
        new((pipe, job) => ((Task)pipe.AsTask()).Let((_, ct) => job(1, ct)).I((_, value) => value)),
        new((pipe, job) => new ValueTask(pipe.AsTask()).I(_ => job(1, default))),
        new((pipe, job) => new ValueTask(pipe.AsTask()).I(_ => new ValueTask<int>(job(1, default)))),
        new((pipe, job) => new ValueTask(pipe.AsTask()).I(_ => 1.I(job))),
        new((pipe, job) => new ValueTask(pipe.AsTask()).I((_, ct) => job(1, ct))),
        new((pipe, job) => new ValueTask(pipe.AsTask()).Let(_ => job(1, default)).I((_, value) => value)),
        new((pipe, job) => new ValueTask(pipe.AsTask()).Let(_ => 1.I(job)).I((_, value) => value)),
        new((pipe, job) => new ValueTask(pipe.AsTask()).Let((_, ct) => job(1, ct)).I((_, value) => value)),
        new((pipe, job) => ((Task)pipe.AsTask()).I(_ => 1.I(job).Let(() => Job()))),
        new((pipe, job) => ((Task)pipe.AsTask()).I(_ => 1.I(job).Let(() => Job()).Let(() => Job()))),
        new((pipe, job) => new ValueTask(pipe.AsTask()).I(_ => 1.I(job).Let(() => Job()))),
        new((pipe, job) => new ValueTask(pipe.AsTask()).I(_ => 1.I(job).Let(() => Job()).Let(() => Job()))),
    ];

    // The same for functions that are not asynchronous.
    protected static readonly Case<Stage>[] SynchronousStages =
    [
        new((pipe, job) => pipe.I(v => Result(job(v, default)))),
        new((pipe, job) => pipe.I(_ => Result(job(1, default)))),
        new((pipe, job) => pipe.I(v => (v, 0)).I((v, _) => Result(job(v, default)))),
        new((pipe, job) => pipe.Let(() => Job()).I(_ => Result(job(1, default)))),
        new((pipe, job) => pipe.Let(() => Job()).I((v, _) => Result(job(v, default)))),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => Job()).I((v, _, _) => Result(job(v, default)))),
        new((pipe, job) => pipe.AsTask().I(_ => Result(job(1, default)))),
        new((pipe, job) => pipe.I(v => (v, 0)).AsTask().I((v, _) => Result(job(v, default)))),
        new((pipe, job) => ValueTask(pipe).I(_ => Result(job(1, default)))),
        new((pipe, job) => ValueTask(pipe.I(v => (v, 0))).I((v, _) => Result(job(v, default)))),
        new((pipe, job) => ((Task)pipe.AsTask()).I(_ => Result(job(1, default)))),
        new((pipe, job) => new ValueTask(pipe.AsTask()).I(_ => Result(job(1, default)))),
    ];

    // These call their function right away: they start with a value, or their function does not take the result.
    protected static readonly Case<Stage>[] StagesThatDoNotWait =
    [
        new((_, job) => 1.I(v => job(v, default))),
        new((_, job) => 1.I(v => v.I(job))),
        new((_, job) => 1.I<int, int>(v => v.I(job))),
        new((_, job) => 1.I((v, ct) => job(v, ct))),
        new((_, job) => 1.I(async v => await Task.FromResult(v.I(job))).I(inner => Ended(inner))),
        new((_, job) => (1, 0).I((v, _) => job(v, default))),
        new((_, job) => (1, 0).I((v, _) => v.I(job))),
        new((_, job) => (1, 0).I((v, _, ct) => job(v, ct))),
        new((_, job) => 1.Let(() => job(1, default)).I((_, value) => value)),
        new((_, job) => 1.Let(() => 1.I(job)).I((_, value) => value)),
        new((_, job) => 1.Let(v => job(v, default)).I((_, value) => value)),
        new((_, job) => 1.Let(v => v.I(job)).I((_, value) => value)),
        new((_, job) => 1.Let((v, ct) => job(v, ct)).I((_, value) => value)),
        new((pipe, job) => pipe.Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => pipe.Let(() => 1.I(job)).I((_, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => job(1, default)).I((_, _, value) => value)),
        new((pipe, job) => pipe.Let(() => Job()).Let(() => 1.I(job)).I((_, _, value) => value)),
        new((pipe, job) => pipe.AsTask().Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => pipe.AsTask().Let(() => 1.I(job)).I((_, value) => value)),
        new((pipe, job) => ValueTask(pipe).Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => ValueTask(pipe).Let(() => 1.I(job)).I((_, value) => value)),
        new((pipe, job) => ((Task)pipe.AsTask()).Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => ((Task)pipe.AsTask()).Let(() => 1.I(job)).I((_, value) => value)),
        new((pipe, job) => new ValueTask(pipe.AsTask()).Let(() => job(1, default)).I((_, value) => value)),
        new((pipe, job) => new ValueTask(pipe.AsTask()).Let(() => 1.I(job)).I((_, value) => value)),
    ];

    // The stages that belong to the pipe they get. On a task, a new pipe starts.
    protected static Case<Stage>[] OnThePipe(IEnumerable<Case<Stage>> stages) =>
        [.. stages.Where(stage => stage.Code.Contains("=> pipe.") && !stage.Code.Contains("AsTask"))];

    private static ValueTask<T> ValueTask<T>(StructuredTask<T> pipe) => new(pipe);
    private static int Result(Task<int> job) => job.GetAwaiter().GetResult();
    private static StructuredTask<TResult> Then<T, TResult>(StructuredTask<T> pipe, Func<T, TResult> func) => pipe.I(func);

    // The result of a pipe that the stage before this one has returned, and so had to wait for.
    private static int Ended(Task<int> pipe)
    {
        Assert.True(pipe.IsCompleted);
        return Result(pipe);
    }
}
