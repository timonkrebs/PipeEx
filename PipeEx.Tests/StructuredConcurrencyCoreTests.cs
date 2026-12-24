using PipeEx.StructuredConcurrency;

namespace PipeEx.Tests;

// Characterization coverage for the StructuredTask-source I overloads (the CheckedChain path), with and
// without Let values: cancellation (raised up-front at the call site and mid-flight while awaiting),
// fault propagation, and CancellationTokenSource ownership/disposal. The existing suites pin these for
// the -> StructuredTask paths (StructuredConcurrencyTests Test9-12) and for success (AsyncLetTests);
// these lock the remaining cancellation/fault/disposal contract ahead of unifying the two chaining
// cores (CheckedChain + ChainInnerStructured) and collapsing the repeated ThrowIfCancellationRequested.
public class StructuredConcurrencyCoreTests
{
    // --- StructuredTask-source I(-> T) / I(-> Task): the CheckedChain path ----------------------

    // The up-front cancellation check runs synchronously inside the chaining call, so an already-cancelled
    // source CTS throws from the I(...) call itself rather than producing a task that later cancels.
    [Fact]
    public void I_StructuredTaskSource_SyncFunc_SourceCtsCanceledBeforeChaining_ThrowsAtCallSite()
    {
        var source = new StructuredTask<int>(Task.FromResult(5), CancellationToken.None);
        source.CancellationTokenSource.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = source.I(v => v + 1); });
    }

    [Fact]
    public void I_StructuredTaskSource_AsyncFunc_SourceCtsCanceledBeforeChaining_ThrowsAtCallSite()
    {
        var source = new StructuredTask<int>(Task.FromResult(5), CancellationToken.None);
        source.CancellationTokenSource.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = source.I(v => Task.FromResult(v + 1)); });
    }

    // A sync projection that throws faults the resulting task (typed Func avoids overload ambiguity that
    // a throwing lambda would introduce between the -> T / -> Task / -> StructuredTask I overloads).
    [Fact]
    public async Task I_StructuredTaskSource_SyncFunc_FuncThrows_FaultsTask()
    {
        var source = new StructuredTask<int>(Task.FromResult(5), CancellationToken.None);
        Func<int, int> faulting = _ => throw new InvalidOperationException("boom");
        var structuredTask = source.I(faulting);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await structuredTask);
        Assert.Equal("boom", ex.Message);
    }

    [Fact]
    public async Task I_StructuredTaskSource_AsyncFunc_FuncThrows_FaultsTask()
    {
        var source = new StructuredTask<int>(Task.FromResult(5), CancellationToken.None);
        Func<int, Task<int>> faulting = async _ => { await Task.Yield(); throw new InvalidOperationException("boom"); };
        var structuredTask = source.I(faulting);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await structuredTask);
        Assert.Equal("boom", ex.Message);
    }

    // The StructuredTask-source chain shares the source's CancellationTokenSource (ownership transfer) and
    // disposing the result disposes that CTS.
    [Fact]
    public async Task I_StructuredTaskSource_SharesCtsAndDisposesAfterAwait()
    {
        var source = new StructuredTask<int>(Task.FromResult(5), CancellationToken.None);
        var result = source.I(v => v + 1);
        Assert.Same(source.CancellationTokenSource, result.CancellationTokenSource);

        using (result) { Assert.Equal(6, await result); }

        Assert.Throws<ObjectDisposedException>(() => result.CancellationTokenSource.Token.ThrowIfCancellationRequested());
    }

    // The token-bridging ctor owns the linked CancellationTokenSource it creates, so disposing the
    // StructuredTask disposes it — releasing the registration the linked source holds on the external
    // token (previously nothing owned it and that registration leaked).
    [Fact]
    public void Ctor_ExternalToken_OwnsLinkedCts_DisposeReleasesIt()
    {
        using var external = new CancellationTokenSource();
        var structuredTask = new StructuredTask<int>(Task.FromResult(5), external.Token);
        structuredTask.Dispose();
        Assert.Throws<ObjectDisposedException>(() => structuredTask.CancellationTokenSource.Token.ThrowIfCancellationRequested());
    }

    // --- -> StructuredTask path (ChainInnerStructured): disposal and fault ----------------------

    [Fact]
    public async Task I_TaskSource_StructuredTaskFunc_DisposesCtsAfterAwait()
    {
        var structuredTask = Task.FromResult(5).I(StructuredDouble);
        using (structuredTask) { Assert.Equal(10, await structuredTask); }
        Assert.Throws<ObjectDisposedException>(() => structuredTask.CancellationTokenSource.Token.ThrowIfCancellationRequested());
    }

    // An inner fault propagates but does not cancel the chain's CancellationTokenSource (a fault is not a
    // cancellation). Pins the ChainInnerStructured fault path that unification must preserve.
    [Fact]
    public async Task I_TaskSource_StructuredTaskFunc_InnerFault_DoesNotCancelCts()
    {
        var structuredTask = Task.FromResult(5).I(StructuredThrow);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await structuredTask);
        Assert.False(structuredTask.CancellationTokenSource.IsCancellationRequested);
    }

    // --- Generated StructuredTask-tuple I overloads: CheckedChain parity (token-free) -----------
    // The generated tuple overloads previously bypassed cancellation with plain awaits; they now mirror
    // the scalar CheckedChain contract, so `tupleSource.I((a, b) => ...)` observes cancellation exactly
    // like `source.I(v => ...)`.

    [Fact]
    public async Task I_TupleStructuredTaskSource_SyncFunc_Success()
    {
        var source = new StructuredTask<(int, int)>(Task.FromResult((2, 3)), CancellationToken.None);
        Assert.Equal(5, await source.I((int a, int b) => a + b));
    }

    [Fact]
    public async Task I_TupleStructuredTaskSource_AsyncFunc_Success()
    {
        var source = new StructuredTask<(int, int)>(Task.FromResult((2, 3)), CancellationToken.None);
        Assert.Equal(6, await source.I((int a, int b) => Task.FromResult(a * b)));
    }

    [Fact]
    public void I_TupleStructuredTaskSource_SyncFunc_SourceCtsCanceledBeforeChaining_ThrowsAtCallSite()
    {
        var source = new StructuredTask<(int, int)>(Task.FromResult((2, 3)), CancellationToken.None);
        source.CancellationTokenSource.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = source.I((int a, int b) => a + b); });
    }

    [Fact]
    public void I_TupleStructuredTaskSource_AsyncFunc_SourceCtsCanceledBeforeChaining_ThrowsAtCallSite()
    {
        var source = new StructuredTask<(int, int)>(Task.FromResult((2, 3)), CancellationToken.None);
        source.CancellationTokenSource.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = source.I((int a, int b) => Task.FromResult(a + b)); });
    }

    // Cancellation requested between chaining and the source completing must skip the projection and
    // complete the chain as canceled (previously the plain awaits ran the projection and completed
    // successfully despite Cancel()).
    [Fact]
    public async Task I_TupleStructuredTaskSource_SyncFunc_CancellationDuringSource_SkipsFuncAndCancels()
    {
        var funcRan = false;
        var sourceTcs = new TaskCompletionSource<(int, int)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new StructuredTask<(int, int)>(sourceTcs.Task, CancellationToken.None);
        var chain = source.I((int a, int b) => { funcRan = true; return a + b; });

        chain.CancellationTokenSource.Cancel();
        sourceTcs.SetResult((2, 3));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await chain);
        Assert.True(((Task<int>)chain).IsCanceled);
        Assert.False(funcRan);
    }

    [Fact]
    public async Task I_TupleStructuredTaskSource_AsyncFunc_CancellationDuringSource_SkipsFuncAndCancels()
    {
        var funcRan = false;
        var sourceTcs = new TaskCompletionSource<(int, int)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var source = new StructuredTask<(int, int)>(sourceTcs.Task, CancellationToken.None);
        var chain = source.I((int a, int b) => { funcRan = true; return Task.FromResult(a + b); });

        chain.CancellationTokenSource.Cancel();
        sourceTcs.SetResult((2, 3));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await chain);
        Assert.True(((Task<int>)chain).IsCanceled);
        Assert.False(funcRan);
    }

    // --- I with Let values: cancellation and fault propagation ----------------------------------

    // The up-front cancellation check runs synchronously here too, so an already-cancelled chain throws
    // from the I(...) call itself.
    [Fact]
    public void I_AfterLet_SourceCtsCanceledBeforeChaining_ThrowsAtCallSite()
    {
        var deferred = 1.Let(() => Task.FromResult(10));
        deferred.CancellationTokenSource.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => { _ = deferred.I((s, d) => s + d); });
    }

    // Cancelling while a Let value is still pending, then completing it, completes the stage as canceled
    // without running its function.
    [Fact]
    public async Task I_AfterLet_CancellationDuringTheValue_SkipsFuncAndCancels()
    {
        var value = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var funcRan = false;
        StructuredTask<int>[] stages =
        [
            1.Let(() => value.Task).I((s, d) => { funcRan = true; return s + d; }),
            1.Let(() => Task.FromResult(2)).Let(() => value.Task).I((s, a, b) => { funcRan = true; return s + a + b; }),
        ];

        foreach (var stage in stages)
            stage.CancellationTokenSource.Cancel();
        value.SetResult(5);

        foreach (var stage in stages)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await stage);
            Assert.True(((Task<int>)stage).IsCanceled);
        }
        Assert.False(funcRan);
    }

    // Cancelling while the source is still pending, then completing it, completes the stage as canceled.
    [Fact]
    public async Task I_AfterLet_CancellationDuringSource_CompletesAsCanceled()
    {
        var sourceTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deferred = new StructuredTask<int>(sourceTcs.Task, CancellationToken.None)
            .Let(v => Task.FromResult(v + 1))
            .I((s, d) => s + d);

        deferred.CancellationTokenSource.Cancel();
        sourceTcs.SetResult(5);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await deferred);
        Assert.True(((Task<int>)deferred).IsCanceled);
    }

    [Fact]
    public async Task I_AfterLet_SourceFaults_Propagates()
    {
        var sourceTcs = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var deferred = new StructuredTask<int>(sourceTcs.Task, CancellationToken.None)
            .Let(v => Task.FromResult(v + 1))
            .I((s, d) => s + d);

        sourceTcs.SetException(new InvalidOperationException("boom"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await deferred);
        Assert.Equal("boom", ex.Message);
    }

    [Fact]
    public async Task I_AfterLet_FuncThrows_FaultsResult()
    {
        Func<int, int, int> projection = (s, d) => throw new InvalidOperationException("boom");
        var deferred = 1.Let(() => Task.FromResult(10)).I(projection);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await deferred);
        Assert.Equal("boom", ex.Message);
    }

    private static StructuredTask<int> StructuredDouble(int v) => v.I<int, int>(w => Task.FromResult(w * 2));
    private static StructuredTask<int> StructuredThrow(int v) => v.I<int, int>(async _ => { await Task.Yield(); throw new InvalidOperationException("boom"); });
}
