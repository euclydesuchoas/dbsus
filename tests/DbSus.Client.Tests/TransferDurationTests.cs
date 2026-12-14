using DbSus.Client.Tests.Fakes;
using DbSus.Client.Transport;
using Xunit;
using static DbSus.Client.Tests.ReadAheadStreamTests;

namespace DbSus.Client.Tests;

// An attempt that fails in a transfer is timed from the last data it received, not from its start:
// a long transfer that went well and then dropped is not a long failure, and one that stalled
// shows how long no data came. Reading without a download times its sequence of failures from
// the same point. Every time here comes from the test's clock, which moves only when the test
// says: while data arrives (ChunkServed), when a transfer stalls (DropFailure), or in a wait.
public sealed class TransferDurationTests : IDisposable
{
    private const string FilePath = "/X/A.dbc";

    private readonly ClientFixture _fixture = new();

    private long _now = TimeSpan.FromHours(3).Ticks;

    private TimeSpan Now => TimeSpan.FromTicks(Interlocked.Read(ref _now));

    public void Dispose() => _fixture.Dispose();

    private void Advance(TimeSpan by) => Interlocked.Add(ref _now, by.Ticks);

    // 25 minutes of a transfer that goes well, then a drop, and the resumption drops too.
    [Fact(Timeout = 30_000)]
    public async Task Streaming_LongGoodTransferThenADrop_IsNotTimedAsAFailure()
    {
        var server = new FakeServer();
        var content = Content(3_000_000, seed: 81);
        server.Add(FilePath, content);
        server.FailNextTransferAfter(2_000_000);
        server.FailNextTransferAfter(1000);
        var first = true;
        server.ChunkServed = () =>
        {
            if (first)
            {
                first = false;
                Advance(TimeSpan.FromMinutes(25));
            }
        };

        var exhausted = await ReadToTheFailureAsync(server, content.Length, TestContext.Current.CancellationToken);

        Assert.Equal(
            $"Streaming {FilePath} failed after 2 attempts: The connection failed during a transfer: Connection reset by the fake server. "
            + "The 2 attempts took 1.0 s, counted from the last data received before the first of them failed, waits between them included. "
            + "Attempts 1 and 2 (transferring, 0.0 s without data each): the connection was lost.",
            exhausted.Message);
    }

    // A transfer that stalls (no data until the read timeout, 30 s here), then a resumption that drops.
    [Fact(Timeout = 30_000)]
    public async Task Streaming_StalledTransferThenADrop_ShowsTheTimeWithoutData()
    {
        var server = new FakeServer();
        var content = Content(3_000_000, seed: 82);
        server.Add(FilePath, content);
        server.FailNextTransferAfter(200_000);
        server.FailNextTransferAfter(1000);
        server.ChunkServed = () => Advance(TimeSpan.FromSeconds(0.1));
        var drops = 0;
        server.DropFailure = () =>
        {
            if (++drops == 1)
            {
                Advance(TimeSpan.FromSeconds(30));
                return new TimeoutException("No data was received for 30 seconds; the connection was closed.");
            }

            return new IOException("Connection reset by the fake server.");
        };

        var exhausted = await ReadToTheFailureAsync(server, content.Length, TestContext.Current.CancellationToken);

        Assert.Equal(
            $"Streaming {FilePath} failed after 2 attempts: The connection failed during a transfer: Connection reset by the fake server. "
            + "The 2 attempts took 31.1 s, counted from the last data received before the first of them failed, waits between them included. "
            + "Attempt 1 (transferring, 30.0 s without data): no data arrived in time. "
            + "Attempt 2 (transferring, 0.0 s without data): the connection was lost.",
            exhausted.Message);
    }

    // A download: each attempt is timed from its last data too, so 25 minutes of a transfer that
    // went well are not shown as the time of a failure. The time of them all still counts from the
    // start of the first, since the attempts are the whole call (the fixture's waits do not move
    // the clock).
    [Fact(Timeout = 30_000)]
    public async Task Download_LongGoodTransferThenADrop_IsNotTimedAsAFailure()
    {
        const string path = "/SIHSUS/200801_/Dados/RDRR2206.dbc";
        _fixture.Server.Add(path, Content(3_000_000, seed: 83));
        _fixture.Server.FailNextTransferAfter(2_000_000);
        _fixture.Server.FailNextTransferAfter(1000);
        var first = true;
        _fixture.Server.ChunkServed = () =>
        {
            if (first)
            {
                first = false;
                Advance(TimeSpan.FromMinutes(25));
            }
        };
        var client = _fixture.Client(configure: o => o.MaxRetries = 1, retryClock: () => Now);

        var exhausted = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.DownloadAsync(path, TestContext.Current.CancellationToken));

        Assert.Equal(
            $"Downloading {path} failed after 2 attempts: The connection failed during a transfer: Connection reset by the fake server. "
            + "The 2 attempts took 25 min, waits between them included. "
            + "Attempts 1 and 2 (transferring, 0.0 s without data each): the connection was lost.",
            exhausted.Message);
    }

    [Fact]
    public void Summary_SaysThatTheTimeOfATransferIsWithoutData()
    {
        var log = new AttemptLog();
        log.Add(Stalled(), TimeSpan.Zero);
        log.Add(Stalled(), TimeSpan.FromSeconds(30));

        Assert.Equal(
            "The 2 attempts took 31.0 s, waits between them included. Attempts 1 and 2 (transferring, 0.0 s to 30.0 s without data): no data arrived in time.",
            log.Describe(TimeSpan.FromSeconds(31)));
    }

    [Fact]
    public void Summary_OneAttemptTimedFromItsLastData_SaysSo()
    {
        var log = new AttemptLog();
        log.Add(Stalled(), TimeSpan.FromSeconds(2));

        Assert.Equal("The attempt took 2.0 s, counted from the last data received before it failed.", log.Describe(TimeSpan.FromSeconds(2), fromLastData: true));
        Assert.Equal("The attempt took 2.0 s.", log.Describe(TimeSpan.FromSeconds(2)));
    }

    // The policy times a failed transfer from its last data, but never from before the attempt.
    [Fact]
    public void Since_IsTheLastDataOfTheAttemptOrItsStart()
    {
        var started = TimeSpan.FromSeconds(10);

        Assert.Equal(started, RetryPolicy.Since(started, Stalled()));
        Assert.Equal(started, RetryPolicy.Since(started, Stalled(TimeSpan.FromSeconds(4))));
        Assert.Equal(TimeSpan.FromSeconds(12), RetryPolicy.Since(started, Stalled(TimeSpan.FromSeconds(12))));
    }

    private static TransientTransportException Stalled(TimeSpan? lastDataAt = null) => new("stalled")
    {
        Step = FtpStep.Transferring,
        Kind = TransientFailureKind.TransferStalled,
        LastDataAt = lastDataAt,
    };

    // Reads a stream of FilePath to its failure, with one retry whose wait moves the clock 1 s.
    private async Task<DatasusRetriesExhaustedException> ReadToTheFailureAsync(FakeServer server, int length, CancellationToken ct)
    {
        var policy = new RetryPolicy(1, TimeSpan.FromMilliseconds(100), (_, _) => { Advance(TimeSpan.FromSeconds(1)); return Task.CompletedTask; }, clock: () => Now);
        using var pool = new ConnectionPool(server.Factory(), 1);
        using var stream = await RemoteReadAheadStream.OpenAsync(pool, policy, RemotePath.Parse(FilePath, FakeServer.Root), Version(length), ct);

        var (_, failure) = ReadAll(stream, new Random(84));

        return Assert.IsType<DatasusRetriesExhaustedException>(failure);
    }
}
