using System.Globalization;
using System.Text;

namespace DbSus.Client.Transport;

/// <summary>
/// The transient failures of the attempts of one operation, for the message of the
/// <see cref="DatasusRetriesExhaustedException"/> that ends it: what each attempt was doing, how
/// it failed and how long it took. Attempts in a row that were doing the same and failed the same
/// way make one group. Past <see cref="MaxGroups"/> groups only the first and the last are kept,
/// so the log and the message stay small whatever the number of retries. It keeps no text of the
/// server or of the FTP library: only the step, the kind of failure, a reply code of three digits
/// and the durations. Not thread-safe: one operation uses it at a time.
/// </summary>
internal sealed class AttemptLog
{
    /// <summary>The most groups the summary shows.</summary>
    internal const int MaxGroups = 6;

    private const int Kept = MaxGroups / 2;

    private readonly List<Group> _first = [];
    private readonly List<Group> _last = [];

    /// <summary>Gets the number of attempts recorded.</summary>
    public int Attempts { get; private set; }

    /// <summary>Records the failure of the next attempt and how long that attempt took.</summary>
    public void Add(TransientTransportException failure, TimeSpan duration)
    {
        Attempts++;
        var code = IsReplyCode(failure.ReplyCode) ? failure.ReplyCode : null;
        var latest = _last.Count > 0 ? _last[_last.Count - 1] : _first.Count > 0 ? _first[_first.Count - 1] : null;
        if (latest is not null && latest.Step == failure.Step && latest.Kind == failure.Kind && latest.Code == code)
        {
            latest.Extend(Attempts, duration);
            return;
        }

        var group = new Group(failure.Step, failure.Kind, code, Attempts, duration);
        if (_first.Count < Kept)
        {
            _first.Add(group);
            return;
        }

        _last.Add(group);
        if (_last.Count > Kept)
        {
            _last.RemoveAt(0);
        }
    }

    /// <summary>
    /// Says how long the attempts took in all (<paramref name="elapsed"/>, to the end of the last,
    /// the waits between them included) and, for more than one attempt, what each group of them
    /// was doing and how it failed. <paramref name="elapsed"/> counts from the start of the first
    /// attempt, or, when <paramref name="fromLastData"/>, from the last data that the first one
    /// received before it failed, and the text says so. An attempt that failed in a transfer is
    /// timed from its last data, if any came, and the text says that its time is without data.
    /// </summary>
    public string Describe(TimeSpan elapsed, bool fromLastData = false)
    {
        if (Attempts <= 1)
        {
            return fromLastData
                ? $"The attempt took {Duration(elapsed)}, counted from the last data received before it failed."
                : $"The attempt took {Duration(elapsed)}.";
        }

        var text = new StringBuilder();
        text.Append("The ").Append(Attempts.ToString(CultureInfo.InvariantCulture)).Append(" attempts took ")
            .Append(Duration(elapsed))
            .Append(fromLastData ? ", counted from the last data received before the first of them failed, waits between them included." : ", waits between them included.");
        foreach (var group in _first)
        {
            text.Append(' ').Append(group.Describe());
        }

        if (_last.Count > 0)
        {
            var from = _first[_first.Count - 1].Last + 1;
            var to = _last[0].First - 1;
            if (to == from)
            {
                text.Append(" Attempt ").Append(from.ToString(CultureInfo.InvariantCulture)).Append(" is not shown here.");
            }
            else if (to > from)
            {
                text.Append(" Attempts ").Append(from.ToString(CultureInfo.InvariantCulture)).Append(to == from + 1 ? " and " : " to ")
                    .Append(to.ToString(CultureInfo.InvariantCulture)).Append(" are not shown here.");
            }

            foreach (var group in _last)
            {
                text.Append(' ').Append(group.Describe());
            }
        }

        return text.ToString();
    }

    /// <summary>
    /// A duration for people to read, in invariant culture: tenths of a second under a minute
    /// (<c>0.3 s</c>, <c>30.0 s</c>), minutes and seconds under an hour (<c>2 min 41 s</c>), hours
    /// and minutes above (<c>1 h 5 min</c>).
    /// </summary>
    internal static string Duration(TimeSpan value)
    {
        var seconds = Math.Max(0, value.TotalSeconds);
        if (Math.Round(seconds, 1) < 60)
        {
            return seconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
        }

        var whole = (long)Math.Round(seconds);
        if (whole < 3600)
        {
            var rest = whole % 60;
            return (whole / 60).ToString(CultureInfo.InvariantCulture) + " min" + (rest == 0 ? string.Empty : " " + rest.ToString(CultureInfo.InvariantCulture) + " s");
        }

        var minutes = (long)Math.Round(seconds / 60);
        var leftover = minutes % 60;
        return (minutes / 60).ToString(CultureInfo.InvariantCulture) + " h" + (leftover == 0 ? string.Empty : " " + leftover.ToString(CultureInfo.InvariantCulture) + " min");
    }

    private static bool IsReplyCode(string? code) => code is { Length: 3 } && code.All(c => c is >= '0' and <= '9');

    private static string Phrase(TransientFailureKind kind, string? code) => kind switch
    {
        TransientFailureKind.ConnectTimedOut => "a connection attempt got no answer in time",
        TransientFailureKind.ConnectRefused => "a connection attempt was refused",
        TransientFailureKind.ConnectFailed => "no connection could be made (the name did not resolve, or every address failed)",
        TransientFailureKind.Unreachable => "the server or its network could not be reached",
        TransientFailureKind.NoAnswer => "the server did not answer in time",
        TransientFailureKind.ConnectionLost => "the connection was lost",
        TransientFailureKind.OtherConnectionFailure => "the connection failed",
        TransientFailureKind.Reply => code is null ? "the server answered with a temporary error" : $"the server answered {code}",
        TransientFailureKind.LibraryFailure => "the FTP library failed unexpectedly",
        TransientFailureKind.ListingUnconfirmed => "the server did not confirm the end of the listing",
        TransientFailureKind.MalformedReply => "the server's answer could not be read",
        TransientFailureKind.ResumeNotOpened => "the resumed transfer did not open in time",
        TransientFailureKind.TransferStalled => "no data arrived in time",
        TransientFailureKind.EndedEarly => "the transfer ended before the end of the file",
        TransientFailureKind.TooMuchData => "the server sent more than the size it announced",
        _ => "a transient failure",
    };

    private sealed class Group(string? step, TransientFailureKind kind, string? code, int attempt, TimeSpan duration)
    {
        public string? Step { get; } = step;

        public TransientFailureKind Kind { get; } = kind;

        public string? Code { get; } = code;

        public int First { get; } = attempt;

        public int Last { get; private set; } = attempt;

        private TimeSpan Shortest { get; set; } = duration;

        private TimeSpan Longest { get; set; } = duration;

        public void Extend(int attempt, TimeSpan duration)
        {
            Last = attempt;
            Shortest = duration < Shortest ? duration : Shortest;
            Longest = duration > Longest ? duration : Longest;
        }

        // "Attempts 2 to 5 (connecting, 30.0 s each): a connection attempt got no answer in time."
        // In a transfer, the time is since the last data: "(transferring, 30.0 s without data)".
        public string Describe()
        {
            var shortest = Duration(Shortest);
            var longest = Duration(Longest);
            var withoutData = Step == FtpStep.Transferring ? " without data" : string.Empty;
            var time = shortest == longest
                ? shortest + withoutData + (First == Last ? string.Empty : " each")
                : shortest + " to " + longest + withoutData;
            var which = First == Last
                ? "Attempt " + First.ToString(CultureInfo.InvariantCulture)
                : "Attempts " + First.ToString(CultureInfo.InvariantCulture) + (Last == First + 1 ? " and " : " to ") + Last.ToString(CultureInfo.InvariantCulture);
            return $"{which} ({(Step is null ? string.Empty : Step + ", ")}{time}): {Phrase(Kind, Code)}.";
        }
    }
}
