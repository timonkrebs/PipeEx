using PipeEx;
using PipeEx.StructuredConcurrency;

// Outside the PipeEx namespace on purpose, like the code that uses the packages
// (see StructuredConcurrencyOverloadResolutionTests).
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
    protected static async Task AssertAllEnd(Task[] pipes, TaskStatus expected)
    {
        await Task.WhenAny(Task.WhenAll(pipes), Task.Delay(Timeout));
        Assert.All(pipes, pipe =>
        {
            Assert.Equal(expected, pipe.Status);
            if (expected == TaskStatus.Faulted)
                Assert.IsType<InvalidOperationException>(pipe.Exception!.InnerException);
        });
    }

    // Every kind of Let: on a value, on a pipe and on a chain that already has a value.
    protected static StructuredTask<int>[] Lets(Func<Task<int>> job) =>
    [
        1.Let(() => job()),
        1.Let(_ => job()),
        1.Let((_, ct) => job()),
        1.Let(_ => Pipe(job())),
        1.Let(_ => 2.Let(() => job())),
        Pipe(Job()).Let(() => job()),
        Pipe(Job()).Let(_ => job()),
        Pipe(Job()).Let((_, ct) => job()),
        Pipe(Job()).Let(_ => Pipe(job())),
        1.Let(() => Job()).Let(() => job()),
        1.Let(() => Job()).Let(_ => job()),
        1.Let(() => Job()).Let((_, ct) => job()),
        1.Let(() => Job()).Let(_ => Pipe(job())),
    ];

    // Every kind of stage that has the pipe of its function as its result, because its overload is not made for
    // pipes: Await has no other, and a generic method like Then hides the type of the function. All of them can
    // be used several times. Then they continue the same source, except the one that starts with a Task.
    protected static Func<Func<StructuredTask<int>>, StructuredTask<StructuredTask<int>>>[] StagesWithAPipeAsResult()
    {
        static StructuredTask<TResult> ThenAfterTask<T, TResult>(Task<T> task, Func<T, TResult> func) => task.I(func);
        static StructuredTask<TResult> Then<T, TResult>(StructuredTask<T> pipe, Func<T, TResult> func) => pipe.I(func);
        static StructuredTask<TResult> ThenPair<T1, T2, TResult>(StructuredTask<(T1, T2)> pipe, Func<T1, T2, TResult> func) => pipe.I(func);

        var pipe = Pipe(Job());
        var pair = Pipe(Task.FromResult((1, 2)));
        var chain = 1.Let(() => Job());
        var longChain = 1.Let(() => Job()).Let(() => Job());
        return
        [
            create => ThenAfterTask(Job(), _ => create()),
            create => Then(pipe, _ => create()),
            create => ThenPair(pair, (_, _) => create()),
            create => chain.Await((_, _) => create()),
            create => longChain.Await((_, _, _) => create()),
        ];
    }

    // Everything that can follow a pipe. Here, Await only joins the values of the Lets after the pipe.
    protected static StructuredTask<int>[] Continue(StructuredTask<int> pipe) =>
    [
        pipe.I(v => v),
        pipe.I(v => Task.FromResult(v)),
        pipe.I((v, ct) => Task.FromResult(v)),
        pipe.I(v => Pipe(Task.FromResult(v))),
        pipe.I(v => (v, v)).I((a, b) => a + b),
        pipe.I(v => (v, v)).I((a, b) => Task.FromResult(a + b)),
        pipe.I(v => (v, v)).I((a, b, ct) => Task.FromResult(a + b)),
        pipe.I(v => (v, v)).I((a, b) => Pipe(Task.FromResult(a + b))),
        pipe.Let(() => Job()).Await((a, b) => a + b),
        pipe.Let(_ => Job()).Await((a, b) => a + b),
        pipe.Let((_, ct) => Job()).Await((a, b) => a + b),
        pipe.Let(_ => Pipe(Job())).Await((a, b) => a + b),
        pipe.Let(() => Job()).Let(() => Job()).Await((a, b, c) => a + b + c),
    ];
}
