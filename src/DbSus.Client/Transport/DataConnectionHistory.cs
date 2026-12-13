using System.Diagnostics;

namespace DbSus.Client.Transport;

/// <summary>A clock that only moves forward, for durations: not the time of day, which can jump.</summary>
internal static class MonotonicClock
{
    private static readonly Stopwatch Watch = Stopwatch.StartNew();

    public static TimeSpan Now() => Watch.Elapsed;
}

/// <summary>
/// When one client last opened a passive data connection to its server, so that the message of a
/// data connection that fails can say whether data connections worked before: one that never
/// worked points to the network (a firewall or NAT that blocks the passive ports), one that worked
/// a while ago points to the server. It keeps one number, the time of the last success, shared by
/// the connections of the client; any thread may record or read it.
/// </summary>
internal sealed class DataConnectionHistory(Func<TimeSpan>? clock = null)
{
    private const long Never = long.MinValue;

    private readonly Func<TimeSpan> _clock = clock ?? MonotonicClock.Now;
    private long _lastSuccess = Never;

    /// <summary>Records that a data connection opened, now.</summary>
    public void Succeeded() => Interlocked.Exchange(ref _lastSuccess, _clock().Ticks);

    /// <summary>Gets how long ago a data connection last opened, or <see langword="null"/> when none has.</summary>
    public TimeSpan? SinceLastSuccess()
    {
        var last = Interlocked.Read(ref _lastSuccess);
        return last == Never ? null : TimeSpan.FromTicks(Math.Max(0, _clock().Ticks - last));
    }
}
