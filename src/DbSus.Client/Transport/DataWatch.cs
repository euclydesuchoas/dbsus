namespace DbSus.Client.Transport;

/// <summary>
/// When data last arrived in the transfers of one attempt, by the clock of the retry policy, so
/// that a failure in a transfer is timed from there: a long transfer that went well and then
/// dropped is not taken for a long failure, and one that stalled shows how long no data came.
/// One reader uses it at a time.
/// </summary>
internal sealed class DataWatch(Func<TimeSpan> clock)
{
    /// <summary>Gets when data last arrived, or <see langword="null"/> when none has.</summary>
    public TimeSpan? Last { get; private set; }

    /// <summary>Records that data arrived, now.</summary>
    public void Received() => Last = clock();

    /// <summary>Marks <paramref name="failure"/> with when data last arrived, and returns it.</summary>
    public TransientTransportException Stamp(TransientTransportException failure)
    {
        failure.LastDataAt ??= Last;
        return failure;
    }
}
