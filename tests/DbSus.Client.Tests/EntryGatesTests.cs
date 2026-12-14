using DbSus.Client.Caching;
using Xunit;

namespace DbSus.Client.Tests;

// The gates of the cache entries: one call at a time per entry, and no gate left once no call
// holds one or waits for it, so that a client that lives long does not keep one per entry.
public class EntryGatesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SameKey_WaitsForTheHolder_AndNothingIsLeftAfterwards()
    {
        var gates = new EntryGates();

        var first = await gates.EnterAsync("entry", Ct);
        var second = gates.EnterAsync("ENTRY", Ct);

        Assert.False(second.IsCompleted);
        Assert.Equal(1, gates.Count);

        first.Dispose();
        (await second).Dispose();

        Assert.Equal(0, gates.Count);
    }

    [Fact]
    public async Task OtherKeys_DoNotWait()
    {
        var gates = new EntryGates();

        using var first = await gates.EnterAsync("a", Ct);
        using var second = await gates.EnterAsync("b", Ct);

        Assert.Equal(2, gates.Count);
    }

    [Fact]
    public async Task CanceledWait_HoldsNothing_AndLeavesNothing()
    {
        var gates = new EntryGates();
        var holder = await gates.EnterAsync("entry", Ct);
        using var cancellation = new CancellationTokenSource();

        var waiting = gates.EnterAsync("entry", cancellation.Token);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.Equal(1, gates.Count);

        holder.Dispose();

        Assert.Equal(0, gates.Count);
        (await gates.EnterAsync("entry", Ct)).Dispose();
        Assert.Equal(0, gates.Count);
    }

    // A wait that is canceled while another call waits for the same key: the gate stays for the
    // one still waiting, which gets it when the holder leaves, and nothing is left at the end.
    [Fact]
    public async Task CanceledWait_WhileAnotherWaits_LeavesTheGateToIt()
    {
        var gates = new EntryGates();
        var holder = await gates.EnterAsync("entry", Ct);
        using var cancellation = new CancellationTokenSource();
        var canceled = gates.EnterAsync("entry", cancellation.Token);
        var waiting = gates.EnterAsync("ENTRY", Ct);

        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        Assert.False(waiting.IsCompleted);
        Assert.Equal(1, gates.Count);

        holder.Dispose();
        (await waiting).Dispose();

        Assert.Equal(0, gates.Count);
    }

    [Fact]
    public async Task DisposingTwice_ReleasesOnce()
    {
        var gates = new EntryGates();
        var first = await gates.EnterAsync("entry", Ct);
        var second = gates.EnterAsync("entry", Ct);
        var third = gates.EnterAsync("entry", Ct);

        first.Dispose();
        first.Dispose();
        var held = await second;

        Assert.False(third.IsCompleted);

        held.Dispose();
        (await third).Dispose();
        Assert.Equal(0, gates.Count);
    }

    // Many calls on a few keys at once: each key is held by one call at a time, and every gate is
    // gone at the end.
    [Fact]
    public async Task ManyCalls_OneHolderPerKey_NoGateLeft()
    {
        var gates = new EntryGates();
        var holders = new int[4];
        var overlaps = 0;

        await Task.WhenAll(Enumerable.Range(0, 200).Select(i => Task.Run(
            async () =>
            {
                var key = i % holders.Length;
                using (await gates.EnterAsync("entry" + key, Ct))
                {
                    if (Interlocked.Increment(ref holders[key]) != 1)
                    {
                        Interlocked.Increment(ref overlaps);
                    }

                    await Task.Yield();
                    Interlocked.Decrement(ref holders[key]);
                }
            },
            Ct)));

        Assert.Equal(0, overlaps);
        Assert.Equal(0, gates.Count);
    }
}
