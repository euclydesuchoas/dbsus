namespace DbSus.Client.Transport;

/// <summary>
/// How a transient failure happened, for the summary of the attempts in the message of
/// <see cref="DatasusRetriesExhaustedException"/>. Set where the failure is made, from the type of
/// the exception and the reply, so that the summary never reads the text of a message.
/// </summary>
internal enum TransientFailureKind
{
    /// <summary>None of the others.</summary>
    Other = 0,

    /// <summary>A connection attempt (control or data) got no answer within the connect timeout.</summary>
    ConnectTimedOut,

    /// <summary>A connection attempt was refused.</summary>
    ConnectRefused,

    /// <summary>No connection could be made: the name did not resolve, or every address failed.</summary>
    ConnectFailed,

    /// <summary>The server or its network could not be reached.</summary>
    Unreachable,

    /// <summary>The server did not answer a command in time.</summary>
    NoAnswer,

    /// <summary>The connection was closed or reset.</summary>
    ConnectionLost,

    /// <summary>
    /// The connection failed in a way that its type and code do not tell, for example an
    /// IOException whose text is not one the client recognizes: it may not have opened, or it may
    /// have dropped.
    /// </summary>
    OtherConnectionFailure,

    /// <summary>The server answered with a transient reply (4xx).</summary>
    Reply,

    /// <summary>The FTP library threw an exception that it is not meant to throw.</summary>
    LibraryFailure,

    /// <summary>The server did not confirm the end of a listing.</summary>
    ListingUnconfirmed,

    /// <summary>The server's answer to SIZE or MDTM was not a size or a time.</summary>
    MalformedReply,

    /// <summary>A transfer that resumes did not open within its own limit.</summary>
    ResumeNotOpened,

    /// <summary>No data arrived within the read timeout during a transfer.</summary>
    TransferStalled,

    /// <summary>A transfer ended before the size the server announced.</summary>
    EndedEarly,

    /// <summary>The server sent more than the size it announced.</summary>
    TooMuchData,
}
