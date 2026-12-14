namespace DbSus.Client.Transport;

/// <summary>
/// Opens connections to the file server. The only implementation today is FTP (FluentFTP); the
/// shape (list, stat, read from an offset) also fits an HTTP transport with range requests, should
/// one ever exist. Tests replace it with an in-memory fake.
/// </summary>
internal interface IDatasusConnectionFactory
{
    Task<IDatasusConnection> ConnectAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One connection to the server. Not thread-safe: the client lends each connection to one
/// operation at a time. Failures are reported as <see cref="FileNotFoundException"/> (the file does
/// not exist), <see cref="TransientTransportException"/> (worth retrying) or any other exception
/// (permanent).
/// </summary>
internal interface IDatasusConnection : IDisposable
{
    /// <summary>
    /// Gets a value indicating whether the connection was closed by force (a cancellation or an
    /// expired read); such a connection is never reused.
    /// </summary>
    bool IsBroken { get; }

    Task<IReadOnlyList<RemoteEntry>> ListAsync(string directory, CancellationToken cancellationToken);

    Task<RemoteFileInfo> GetInfoAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Opens the file for reading from <paramref name="offset"/>. The stream must be disposed before
    /// the connection is used again; disposing it before the end may leave the connection unusable.
    /// </summary>
    Task<Stream> OpenReadAsync(string path, long offset, CancellationToken cancellationToken);
}

internal sealed class RemoteEntry(string name, long size, bool isDirectory)
{
    public string Name { get; } = name;

    public long Size { get; } = size;

    public bool IsDirectory { get; } = isDirectory;
}

internal sealed class RemoteFileInfo(long size, DateTime lastModifiedUtc)
{
    public long Size { get; } = size;

    public DateTime LastModifiedUtc { get; } = lastModifiedUtc;

    public bool SameVersionAs(RemoteFileInfo other) => Size == other.Size && LastModifiedUtc == other.LastModifiedUtc;
}

/// <summary>A failure worth retrying: dropped connection, timeout, or an FTP 4xx reply.</summary>
internal sealed class TransientTransportException : IOException
{
    public TransientTransportException()
    {
    }

    public TransientTransportException(string message)
        : base(message)
    {
    }

    public TransientTransportException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public TransientTransportException(string message, string? replyCode, Exception? innerException = null)
        : base(message, innerException)
    {
        ReplyCode = replyCode;
        Kind = replyCode is null ? TransientFailureKind.Other : TransientFailureKind.Reply;
    }

    /// <summary>Gets the FTP reply code (4xx), or null for a dropped connection or a timeout.</summary>
    public string? ReplyCode { get; }

    /// <summary>
    /// Gets a value indicating whether the failure is an exception that the FTP library is not
    /// meant to throw, in which case it is the <see cref="Exception.InnerException"/>.
    /// </summary>
    public bool IsLibraryFailure { get; set; }

    /// <summary>Gets or sets a value indicating whether the failure is a step that ran out of its own time limit.</summary>
    public bool IsExpiredLimit { get; set; }

    /// <summary>
    /// Gets or sets what the attempt was doing, in a few words (<c>connecting</c>, <c>listing</c>,
    /// <c>transferring</c>), for the summary of the attempts; <see langword="null"/> when unknown.
    /// </summary>
    public string? Step { get; set; }

    /// <summary>Gets or sets how the failure happened, for the summary of the attempts.</summary>
    public TransientFailureKind Kind { get; set; }

    /// <summary>
    /// Gets or sets when data last arrived in the transfer that failed, by the clock of the retry
    /// policy (see <see cref="DataWatch"/>); <see langword="null"/> when no data arrived, or the
    /// failure is not in a transfer. The attempt is then timed from there, not from its start.
    /// </summary>
    public TimeSpan? LastDataAt { get; set; }
}
