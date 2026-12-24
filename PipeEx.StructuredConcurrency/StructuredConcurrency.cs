using System.Runtime.CompilerServices;

namespace PipeEx.StructuredConcurrency;

/// <summary>
/// Extension methods for asynchronous pipes: <c>I</c> adds a stage, <c>Let</c> runs a function alongside the stages,
/// and <c>Await</c> joins its result.
/// </summary>
public static partial class StructuredConcurrency
{
    /// <summary>Starts a pipe: applies the asynchronous <paramref name="func"/> to <paramref name="source"/>.</summary>
    [OverloadResolutionPriority(1)]
    public static async StructuredTask<TResult> I<TSource, TResult>(this TSource source, Func<TSource, Task<TResult>> func)
    {
        return await func(source).ConfigureAwait(false);
    }

    /// <summary>Starts a pipe: the one that <paramref name="func"/> returns for <paramref name="source"/>.</summary>
    public static StructuredTask<TResult> I<TSource, TResult>(this TSource source, Func<TSource, StructuredTask<TResult>> func)
    {
        return func(source);
    }

    // The overloads for a Task or StructuredTask source outrank the ones for a plain value. Otherwise a stage
    // that ignores its value, e.g. task.I(async _ => await NotifyAsync()), would take the task itself for the
    // value: it would start before the task has finished, and a failure of the task would get lost.
    // The I members of StructuredTask<T> do the same against the I of the PipeEx package.
    // A Task becomes a pipe first, so that a stage works the same way on both.

    /// <summary>
    /// Adds a stage to the pipe: applies <paramref name="func"/> to the result of the previous one. The stage also
    /// waits for a <see cref="Task"/> that <paramref name="func"/> returns, but not for a <see cref="ValueTask"/>.
    /// </summary>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, TResult> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, TResult})"/>
    /// <exception cref="OperationCanceledException">The pipe has already been cancelled.</exception>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, TResult> func)
    {
        source.CancellationTokenSource.Token.ThrowIfCancellationRequested();
        var outer = source.Continue();
        return new StructuredTask<TResult>(CheckedChain(outer, (s, ct) => Completed(func(s), outer, ct)), outer);
    }

    /// <summary>
    /// Adds a stage to the pipe: applies the asynchronous <paramref name="func"/> to the result of the previous one.
    /// </summary>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, Task<TResult>> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <summary>
    /// Adds a stage to the pipe: applies <paramref name="func"/> to the result of the previous one and waits for the
    /// pipe that it returns. Cancelling the pipe also cancels the returned one.
    /// </summary>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, StructuredTask<TResult>> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, Task{TResult}})"/>
    /// <exception cref="OperationCanceledException">The pipe has already been cancelled.</exception>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, Task<TResult>> func)
        => new StructuredTask<TResult>(CheckedChain(source, func), source);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, StructuredTask{TResult}})"/>
    [OverloadResolutionPriority(2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, StructuredTask<TResult>> func)
    {
        var outer = source.Continue();
        return new StructuredTask<TResult>(ChainInnerStructured(outer, func), outer);
    }

    // Every overload that takes a token has a negative priority: here, on Let and on the generated tuple
    // overloads. So a token-free overload wins whenever both fit, e.g. for a method that exists with and
    // without a token, or for (a, b) => ... on a pair, which could also mean the pair and a token. Among
    // the token overloads the most specific source wins, so a job that ignores its value still waits for
    // the source. C# compares priorities only within one class, which is why the generated tuple
    // overloads are part of this one.

    /// <summary>
    /// Starts a pipe: applies the asynchronous <paramref name="func"/> to <paramref name="source"/>.
    /// <paramref name="func"/> also gets the token of the pipe, so that cancelling the pipe can interrupt it while it
    /// is running.
    /// </summary>
    [OverloadResolutionPriority(-4)]
    public static StructuredTask<TResult> I<TSource, TResult>(this TSource source, Func<TSource, CancellationToken, Task<TResult>> func)
        => I(new StructuredTask<TSource>(Task.FromResult(source)), func);

    /// <summary>
    /// Adds a stage to the pipe: applies the asynchronous <paramref name="func"/> to the result of the previous one.
    /// <paramref name="func"/> also gets the token of the pipe, so that cancelling the pipe can interrupt it while it
    /// is running.
    /// </summary>
    [OverloadResolutionPriority(-3)]
    public static StructuredTask<TResult> I<TSource, TResult>(this Task<TSource> source, Func<TSource, CancellationToken, Task<TResult>> func)
        => I(new StructuredTask<TSource>(source), func);

    /// <inheritdoc cref="I{TSource, TResult}(Task{TSource}, Func{TSource, CancellationToken, Task{TResult}})"/>
    /// <exception cref="OperationCanceledException">The pipe has already been cancelled.</exception>
    [OverloadResolutionPriority(-2)]
    public static StructuredTask<TResult> I<TSource, TResult>(this StructuredTask<TSource> source, Func<TSource, CancellationToken, Task<TResult>> func)
        => new StructuredTask<TResult>(CheckedChain(source, func), source);

    /// <summary>
    /// Awaits <paramref name="task"/>, then observes <paramref name="ct"/>, so an awaiting chain stops after
    /// the current await once cancellation is requested. Shared by the awaiting <c>I</c> / <c>Let</c> /
    /// <c>Await</c> overloads. It must not check before the await: <paramref name="task"/> can be a job that
    /// has just been started, and throwing there would end the chain while that job is still running.
    /// </summary>
    internal static async Task<T> CheckedAwait<T>(this Task<T> task, CancellationToken ct)
    {
        var result = await task.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return result;
    }

    /// <summary>
    /// Completes with <paramref name="result"/>, after waiting for it if it is a task or a pipe itself. A
    /// function that returns a plain <see cref="Task"/> has no value to pass on, so it binds to the overloads
    /// for synchronous functions, and <c>Await</c> has no others. What it returns still belongs to the stage:
    /// the stage ends, fails or is cancelled with it. A pipe also belongs to <paramref name="outer"/>, see
    /// <see cref="RunInnerStructured"/>. The same goes for a task that <c>Let</c> gets as its source.
    /// </summary>
    private static async Task<TResult> Completed<TResult>(TResult result, StructuredTask? outer = null, CancellationToken ct = default)
    {
        if (result is Task task)
            await task.ConfigureAwait(false);
        else if (result is StructuredTask inner)
            await inner.RunInside(outer, ct).ConfigureAwait(false);
        return result;
    }

    /// <summary>
    /// Awaits <paramref name="source"/> and applies <paramref name="map"/>, observing the source's
    /// cancellation token up front and after each await. Shared by the <see cref="StructuredTask{T}"/>-source
    /// <c>I</c> and <c>Let</c> overloads so the cancellation-check pattern lives in one place. The up-front
    /// check runs synchronously so an already-cancelled source throws from the chaining call itself; the
    /// trailing check of the source await runs before <paramref name="map"/> is invoked, so cancellation
    /// observed after the source completes still skips the factory.
    /// </summary>
    private static Task<TResult> CheckedChain<TSource, TResult>(StructuredTask<TSource> source, Func<TSource, Task<TResult>> map)
    {
        var ct = source.CancellationTokenSource.Token;
        ct.ThrowIfCancellationRequested();
        return Impl();

        async Task<TResult> Impl()
        {
            var s = await source.Task.CheckedAwait(ct).ConfigureAwait(false);
            return await map(s).CheckedAwait(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Cancellation-token-aware overload of
    /// <see cref="CheckedChain{TSource,TResult}(StructuredTask{TSource}, Func{TSource, Task{TResult}})"/>:
    /// hands the source's cancellation token to <paramref name="map"/> so the chained job can observe
    /// cancellation and stop while it runs, not only between stages. The token is still observed up front
    /// and after each await, so the up-front (synchronous) check still throws from the chaining call on
    /// an already-cancelled source, and even a job that ignores the token it was handed cannot complete
    /// the chain successfully — the checkpoint after it discards the result and completes the chain as
    /// canceled.
    /// </summary>
    private static Task<TResult> CheckedChain<TSource, TResult>(StructuredTask<TSource> source, Func<TSource, CancellationToken, Task<TResult>> map)
    {
        var ct = source.CancellationTokenSource.Token;
        ct.ThrowIfCancellationRequested();
        return Impl();

        async Task<TResult> Impl()
        {
            var s = await source.Task.CheckedAwait(ct).ConfigureAwait(false);
            return await map(s, ct).CheckedAwait(ct).ConfigureAwait(false);
        }
    }

    // A pipe can be disposed while it is still running, for example by a method that declares it with "using"
    // and returns it without awaiting it. It must still end the way it would have ended otherwise. Therefore,
    // every stage reads its token when it is created: a disposed CancellationTokenSource no longer hands out
    // its token, but one that has been read before still works. Its Cancel method throws as well, which must
    // not get in the way either: a disposed pipe just cannot be cancelled any more.
    private static void CancelUnlessDisposed(CancellationTokenSource cts) => RunWithEnoughStack(() =>
    {
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    });

    /// <summary>
    /// Runs <paramref name="action"/>, or starts it on another thread if the stack of this one is almost full.
    /// Cancelling or disposing a pipe goes on to the pipes inside it. A function that calls itself, for example
    /// to poll something, can nest thousands of them, and a stack overflow would end the process.
    /// </summary>
    internal static void RunWithEnoughStack(Action action)
    {
        // Waiting for the other thread could cause a deadlock: if the pipes end there, that thread waits until
        // the cancellation callbacks on this one have returned.
        if (RuntimeHelpers.TryEnsureSufficientExecutionStack())
            action();
        else
            _ = Task.Run(action);
    }

    /// <summary>
    /// Waits for the end of <paramref name="inner"/>, a pipe that a function has returned to the pipe
    /// <paramref name="outer"/>, and passes the cancellation of the outer pipe on to it. The inner pipe may
    /// ignore it, for example because it has already been disposed, and complete normally. The checkpoint
    /// after it still ends the outer pipe as canceled, matching the Task-returning overloads.
    /// </summary>
    internal static async Task<TResult> RunInnerStructured<TResult>(StructuredTask<TResult> inner, StructuredTask? outer, CancellationToken ct)
    {
        try
        {
            using var registration = ct.Register(() => CancelUnlessDisposed(inner.CancellationTokenSource));
            return await ((Task<TResult>)inner).CheckedAwait(ct).ConfigureAwait(false);
        }
        finally
        {
            outer?.TakeOver(inner);
        }
    }

    /// <summary>
    /// Shared worker behind the source-awaiting <c>... -&gt; StructuredTask</c> chains (the <c>I</c>
    /// overloads and the <c>StructuredTask</c>-source <c>Let</c>): awaits
    /// <paramref name="source"/>, then — only if cancellation has not been requested — invokes
    /// <paramref name="func"/> for the inner StructuredTask and waits for it. If the source or the factory
    /// is cancelled, the rest of the pipe is cancelled too. When <paramref name="deferStart"/> is set the
    /// worker yields before reading <paramref name="source"/>, so a deferred (<c>Let</c>) chain can still be
    /// cancelled at the call site before the factory runs even when the source has already completed; the
    /// awaiting <c>I</c> overloads leave it unset and start synchronously as before.
    /// </summary>
    private static async Task<TResult> ChainInnerStructured<TSource, TResult>(StructuredTask<TSource> source, Func<TSource, StructuredTask<TResult>> func, bool deferStart = false)
    {
        var ct = source.CancellationTokenSource.Token;
        if (deferStart)
            await Task.Yield();

        StructuredTask<TResult> inner;
        try
        {
            inner = func(await source.Task.CheckedAwait(ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            CancelUnlessDisposed(source.CancellationTokenSource);
            throw;
        }

        return await RunInnerStructured(inner, source, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Starts a pipe with <paramref name="source"/> and adds a value to it: the asynchronous <paramref name="func"/>
    /// runs alongside the stages, and <c>Await</c> joins its result.
    /// </summary>
    /// <remarks>
    /// Without an <c>Await</c>, the pipe waits for the value at its end. If the value fails, so does the pipe.
    /// </remarks>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(this TSource source, Func<Task<TDeferred>> func) =>
        new StructuredDeferredTask<TSource, TDeferred>(Completed(source), func(), new CancellationTokenSource());

    /// <inheritdoc cref="Let{TSource, TDeferred}(TSource, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(this TSource source, Func<TSource, Task<TDeferred>> func) =>
        new StructuredDeferredTask<TSource, TDeferred>(Completed(source), func(source), new CancellationTokenSource());

    /// <summary>
    /// Starts a pipe with <paramref name="source"/> and adds a value to it: the asynchronous <paramref name="func"/>
    /// runs alongside the stages, and <c>Await</c> joins its result. <paramref name="func"/> also gets the token of the
    /// pipe, so that cancelling the pipe can interrupt it while it is running.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(TSource, Func{Task{TDeferred}})"/>
    [OverloadResolutionPriority(-4)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(this TSource source, Func<TSource, CancellationToken, Task<TDeferred>> func)
    {
        var cts = new CancellationTokenSource();
        try
        {
            return new StructuredDeferredTask<TSource, TDeferred>(Completed(source), func(source, cts.Token), cts);
        }
        catch
        {
            // A factory that throws synchronously surfaces at the call site (matching the token-free
            // value-source Let); dispose the token source created up-front so it does not leak.
            cts.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Adds a value to the pipe: the asynchronous <paramref name="func"/> starts with the result of the previous stage
    /// and runs alongside the next ones. <c>Await</c> joins its result.
    /// </summary>
    /// <remarks>
    /// Without an <c>Await</c>, the pipe waits for the value at its end. If the value fails, so does the pipe.
    /// </remarks>
    /// <exception cref="OperationCanceledException">The pipe has already been cancelled.</exception>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(this StructuredTask<TSource> source, Func<TSource, Task<TDeferred>> func)
        => new StructuredDeferredTask<TSource, TDeferred>(source, CheckedChain(source, func));

    /// <summary>
    /// Adds a value to the pipe: the asynchronous <paramref name="func"/> starts with the result of the previous stage
    /// and runs alongside the next ones. <c>Await</c> joins its result. <paramref name="func"/> also gets the token of
    /// the pipe, so that cancelling the pipe can interrupt it while it is running.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(StructuredTask{TSource}, Func{TSource, Task{TDeferred}})"/>
    // Ranked below the deferred-source overload, which has to win when chaining onto a deferred task.
    [OverloadResolutionPriority(-3)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(this StructuredTask<TSource> source, Func<TSource, CancellationToken, Task<TDeferred>> func)
        => new StructuredDeferredTask<TSource, TDeferred>(source, CheckedChain(source, func));

    /// <summary>
    /// Adds a value to the pipe: the asynchronous <paramref name="func"/> starts right away and runs alongside the
    /// stages. <c>Await</c> joins its result.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(StructuredTask{TSource}, Func{TSource, Task{TDeferred}})"/>
    // The job starts right away, so check first: on a cancelled pipe, nothing would wait for it.
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(this StructuredTask<TSource> source, Func<Task<TDeferred>> func)
    {
        source.CancellationTokenSource.Token.ThrowIfCancellationRequested();
        return new StructuredDeferredTask<TSource, TDeferred>(source, func());
    }

    /// <inheritdoc cref="Let{TSource, TDeferred}(StructuredTask{TSource}, Func{TSource, Task{TDeferred}})"/>
    // Prioritised above the StructuredTask-source Let (which carries OverloadResolutionPriority(1) and
    // matches a StructuredDeferredTask via inheritance) so that chaining a source-arg Let onto a deferred
    // task keeps the earlier deferred instead of collapsing back to a single-deferred result. Also above
    // the StructuredTask-returning overload below, which an async lambda would otherwise prefer.
    [OverloadResolutionPriority(3)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(this StructuredDeferredTask<TSource, TDeferred1> source, Func<TSource, Task<TDeferred2>> func)
        => new StructuredDeferredTask<TSource, TDeferred1, TDeferred2>(source, CheckedChain(source, func));

    /// <inheritdoc cref="Let{TSource, TDeferred}(StructuredTask{TSource}, Func{TSource, CancellationToken, Task{TDeferred}})"/>
    [OverloadResolutionPriority(-2)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(this StructuredDeferredTask<TSource, TDeferred1> source, Func<TSource, CancellationToken, Task<TDeferred2>> func)
        => new StructuredDeferredTask<TSource, TDeferred1, TDeferred2>(source, CheckedChain(source, func));

    /// <inheritdoc cref="Let{TSource, TDeferred}(StructuredTask{TSource}, Func{TSource, StructuredTask{TDeferred}})"/>
    // A StructuredTask-returning factory chained onto a deferred task must also keep the earlier
    // deferred: without this overload it binds the StructuredTask-source Let via inheritance and Await
    // can no longer join the earlier deferred. Mirrors the Task-returning deferred-source overload
    // above; the chain's CancellationTokenSource is shared through the two-deferred carrier.
    [OverloadResolutionPriority(2)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(this StructuredDeferredTask<TSource, TDeferred1> source, Func<TSource, StructuredTask<TDeferred2>> func)
    {
        source.CancellationTokenSource.Token.ThrowIfCancellationRequested();
        var outer = new StructuredDeferredTask<TSource, TDeferred1>(source.Task, source, source.deferredTask1);
        return new StructuredDeferredTask<TSource, TDeferred1, TDeferred2>(outer, ChainInnerStructured(outer, func, deferStart: true));
    }

    /// <inheritdoc cref="Let{TSource, TDeferred}(StructuredTask{TSource}, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2>(this StructuredDeferredTask<TSource, TDeferred1> source, Func<Task<TDeferred2>> func)
    {
        source.CancellationTokenSource.Token.ThrowIfCancellationRequested();
        return new StructuredDeferredTask<TSource, TDeferred1, TDeferred2>(source, func());
    }

    /// <summary>Not supported: a pipe can have at most two <c>Let</c> values.</summary>
    // async-let carries at most two deferred values (there is no three-deferred carrier and no four-arg
    // Await). A third Let would otherwise bind to the inherited two-deferred overload and silently drop a
    // deferred, so make it a loud compile error.
    [OverloadResolutionPriority(4)]
    [Obsolete("a pipe can have at most two Let values; join them with Await and continue with I before adding another one.", true)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2, TDeferred3>(this StructuredDeferredTask<TSource, TDeferred1, TDeferred2> source, Func<TSource, Task<TDeferred3>> func)
        => throw new NotSupportedException();

    /// <summary>Not supported: a pipe can have at most two <c>Let</c> values.</summary>
    [OverloadResolutionPriority(4)]
    [Obsolete("a pipe can have at most two Let values; join them with Await and continue with I before adding another one.", true)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2, TDeferred3>(this StructuredDeferredTask<TSource, TDeferred1, TDeferred2> source, Func<Task<TDeferred3>> func)
        => throw new NotSupportedException();

    /// <summary>Not supported: a pipe can have at most two <c>Let</c> values.</summary>
    // The cancellation-aware third Let must be a loud compile error too, otherwise it would bind to the
    // two-deferred token overload (via inheritance) and silently drop a deferred.
    [OverloadResolutionPriority(-1)]
    [Obsolete("a pipe can have at most two Let values; join them with Await and continue with I before adding another one.", true)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2, TDeferred3>(this StructuredDeferredTask<TSource, TDeferred1, TDeferred2> source, Func<TSource, CancellationToken, Task<TDeferred3>> func)
        => throw new NotSupportedException();

    /// <summary>Not supported: a pipe can have at most two <c>Let</c> values.</summary>
    // ...and likewise for a StructuredTask-returning factory, which would otherwise bind to the
    // two-deferred structured overload (via inheritance) and silently drop both deferreds.
    [OverloadResolutionPriority(4)]
    [Obsolete("a pipe can have at most two Let values; join them with Await and continue with I before adding another one.", true)]
    public static StructuredDeferredTask<TSource, TDeferred1, TDeferred2> Let<TSource, TDeferred1, TDeferred2, TDeferred3>(this StructuredDeferredTask<TSource, TDeferred1, TDeferred2> source, Func<TSource, StructuredTask<TDeferred3>> func)
        => throw new NotSupportedException();

    /// <summary>
    /// Starts a pipe with <paramref name="source"/> and adds a value to it: the pipe that <paramref name="func"/>
    /// returns runs alongside the stages, and <c>Await</c> joins its result. Cancelling the pipe also cancels the
    /// returned one.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(TSource, Func{Task{TDeferred}})"/>
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(this TSource source, Func<TSource, StructuredTask<TDeferred>> func)
    {
        // Invoke the factory eagerly so its synchronous exceptions surface at the Let call site, matching
        // the Task-returning value-source Let overload.
        var inner = func(source);
        var outer = new StructuredTask<TSource>(Completed(source));
        return new StructuredDeferredTask<TSource, TDeferred>(outer, RunInnerStructured(inner, outer, outer.CancellationTokenSource.Token));
    }

    /// <summary>
    /// Adds a value to the pipe: <paramref name="func"/> starts with the result of the previous stage, and the pipe
    /// that it returns runs alongside the next ones. <c>Await</c> joins its result. Cancelling the pipe also cancels
    /// the returned one.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(StructuredTask{TSource}, Func{TSource, Task{TDeferred}})"/>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TDeferred>(this StructuredTask<TSource> source, Func<TSource, StructuredTask<TDeferred>> func)
    {
        source.CancellationTokenSource.Token.ThrowIfCancellationRequested();
        var outer = source.Continue();
        return new StructuredDeferredTask<TSource, TDeferred>(outer, ChainInnerStructured(outer, func, deferStart: true));
    }

    /// <summary>
    /// Starts a pipe with <paramref name="source"/> and adds a value to it: the pipe that <paramref name="func"/>
    /// returns runs alongside the stages, and <c>Await</c> joins the value that it has from its own <c>Let</c>.
    /// Cancelling the pipe also cancels the returned one.
    /// </summary>
    /// <inheritdoc cref="Let{TSource, TDeferred}(TSource, Func{Task{TDeferred}})"/>
    // Await also waits for the returned chain's own source, so a failure there is not lost.
    public static StructuredDeferredTask<TSource, TDeferred> Let<TSource, TSource2, TDeferred>(this TSource source, Func<TSource, StructuredDeferredTask<TSource2, TDeferred>> func)
        => source.Let(s => (StructuredTask<TDeferred>)func(s).Await((_, deferred) => deferred));

    /// <summary>
    /// Awaits the source and the deferred result and projects them with <paramref name="func"/>.
    /// </summary>
    /// <typeparam name="TSource">The type of the source object.</typeparam>
    /// <typeparam name="TDeferredSource">The type of the deferred result.</typeparam>
    /// <typeparam name="TResult">The type produced by the projection.</typeparam>
    /// <param name="source">The deferred task carrying the source and the deferred result.</param>
    /// <param name="func">The projection applied to the source and the deferred result. The pipe also waits for a task that it returns.</param>
    /// <exception cref="OperationCanceledException">The pipe has already been cancelled.</exception>
    public static StructuredDeferredTask<TResult, TDeferredSource> Await<TSource, TDeferredSource, TResult>(this StructuredDeferredTask<TSource, TDeferredSource> source, Func<TSource, TDeferredSource, TResult> func)
    {
        var ct = source.CancellationTokenSource.Token;
        ct.ThrowIfCancellationRequested();
        var outer = source.Continue();
        return new StructuredDeferredTask<TResult, TDeferredSource>(Run(), outer, source.deferredTask1);

        async Task<TResult> Run()
        {
            var s = await source.Task.CheckedAwait(ct).ConfigureAwait(false);
            var d = await source.deferredTask1.CheckedAwait(ct).ConfigureAwait(false);
            return await Completed(func(s, d), outer, ct).CheckedAwait(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Awaits the source and both deferred results and projects them with <paramref name="func"/>.
    /// On success every deferred result is awaited; when an earlier await fails, the first failure
    /// propagates and the deferred results the projection never reached are still observed (their
    /// faults cannot surface as unobserved task exceptions). The projection is free to ignore any
    /// argument it does not need (e.g. by using a discard parameter).
    /// </summary>
    /// <typeparam name="TSource">The type of the source object.</typeparam>
    /// <typeparam name="TDeferredSource1">The type of the first deferred result.</typeparam>
    /// <typeparam name="TDeferredSource2">The type of the second deferred result.</typeparam>
    /// <typeparam name="TResult">The type produced by the projection.</typeparam>
    /// <param name="source">The deferred task carrying the source and the two deferred results.</param>
    /// <param name="func">The projection applied to the source and the two deferred results. The pipe also waits for a task that it returns.</param>
    /// <exception cref="OperationCanceledException">The pipe has already been cancelled.</exception>
    [OverloadResolutionPriority(1)]
    public static StructuredDeferredTask<TResult, TDeferredSource1, TDeferredSource2> Await<TSource, TDeferredSource1, TDeferredSource2, TResult>(this StructuredDeferredTask<TSource, TDeferredSource1, TDeferredSource2> source, Func<TSource, TDeferredSource1, TDeferredSource2, TResult> func)
    {
        var ct = source.CancellationTokenSource.Token;
        ct.ThrowIfCancellationRequested();
        var outer = source.Continue();
        return new StructuredDeferredTask<TResult, TDeferredSource1, TDeferredSource2>(Run(), outer, source.deferredTask1, source.deferredTask2);

        async Task<TResult> Run()
        {
            var s = await source.Task.CheckedAwait(ct).ConfigureAwait(false);
            var d1 = await source.deferredTask1.CheckedAwait(ct).ConfigureAwait(false);
            var d2 = await source.deferredTask2.CheckedAwait(ct).ConfigureAwait(false);
            return await Completed(func(s, d1, d2), outer, ct).CheckedAwait(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Not supported: this pipe has two <c>Let</c> values, so <paramref name="func"/> needs three parameters.
    /// </summary>
    // A two-argument projection on a two-deferred chain would bind the inherited two-argument Await and
    // silently leave out the second deferred, so make it a loud compile error: use the three-argument
    // projection and discard what you do not need.
    [OverloadResolutionPriority(2)]
    [Obsolete("this chain carries two deferred values; use the three-argument Await projection and discard any value you do not need.", true)]
    public static StructuredDeferredTask<TResult, TDeferredSource1> Await<TSource, TDeferredSource1, TDeferredSource2, TResult>(this StructuredDeferredTask<TSource, TDeferredSource1, TDeferredSource2> source, Func<TSource, TDeferredSource1, TResult> func)
        => throw new NotSupportedException();
}
