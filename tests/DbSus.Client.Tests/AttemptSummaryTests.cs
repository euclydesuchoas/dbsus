using DbSus.Client.Transport;
using FluentFTP;
using Xunit;

namespace DbSus.Client.Tests;

// The message of DatasusRetriesExhaustedException: the beginning as it always was, then how long
// the attempts took and what each one was doing. Time comes from a clock that the tests move: each
// attempt moves it by how long the test says the attempt took, and each wait by a fixed amount,
// so nothing depends on the real clock. The last failures are made by FtpConnection.Translate,
// as the transport makes them.
public class AttemptSummaryTests
{
    private const string Host = "ftp.datasus.gov.br";

    private static readonly FtpStep Connecting = FtpStep.Connecting(Host, 21);

    private static readonly FtpStep Listing = FtpStep.Listing("/dissemin/publicos/SIM/CID10/DORES", Host, 21);

    private TimeSpan _now = TimeSpan.FromHours(3);

    [Theory]
    [InlineData(0, "0.0 s")]
    [InlineData(0.04, "0.0 s")]
    [InlineData(0.25, "0.3 s")]
    [InlineData(30, "30.0 s")]
    [InlineData(59.94, "59.9 s")]
    [InlineData(59.96, "1 min")]
    [InlineData(120, "2 min")]
    [InlineData(161, "2 min 41 s")]
    [InlineData(3599.6, "1 h")]
    [InlineData(3725, "1 h 2 min")]
    [InlineData(-1, "0.0 s")]
    public void Duration_IsForPeopleToRead(double seconds, string expected)
    {
        Assert.Equal(expected, AttemptLog.Duration(TimeSpan.FromSeconds(seconds)));
    }

    // The server never answers: every attempt waits the whole connect timeout.
    [Fact]
    public async Task ServerNeverAnswers()
    {
        var exception = await RunAsync(2, _ => Fail(Connecting, TimeSpan.FromSeconds(30), new TimeoutException("Timed out trying to connect to IP #1")));

        Assert.Equal(
            "Listing /SIM/CID10/DORES failed after 3 attempts: FTP transport failure while connecting to ftp.datasus.gov.br:21: Timed out trying to connect to IP #1. "
            + "The 3 attempts took 1 min 33 s, waits between them included. "
            + "Attempts 1 to 3 (connecting, 30.0 s each): a connection attempt got no answer in time.",
            exception.Message);
        Assert.Equal(3, exception.Attempts);
        Assert.Null(exception.FtpReplyCode);
    }

    // The control connection drops in the middle of the listing; then the server stops answering.
    [Fact]
    public async Task ControlConnectionDropsInTheMiddle_ThenTheServerStopsAnswering()
    {
        var connects = 1;
        var exception = await RunAsync(2, attempt => attempt == 1
            ? Fail(Listing, TimeSpan.FromSeconds(0.2), new IOException("Unable to read data from the transport connection: An existing connection was forcibly closed by the remote host."), () => connects++)
            : Fail(Connecting, TimeSpan.FromSeconds(30), new TimeoutException("Timed out trying to connect to IP #1")));

        Assert.Equal(
            "Listing /SIM/CID10/DORES failed after 3 attempts: FTP transport failure while connecting to ftp.datasus.gov.br:21: Timed out trying to connect to IP #1. "
            + "The 3 attempts took 1 min 3 s, waits between them included. "
            + "Attempt 1 (listing, 0.2 s): the connection failed. "
            + "Attempts 2 and 3 (connecting, 30.0 s each): a connection attempt got no answer in time.",
            exception.Message);
    }

    // A data connection fails at every attempt, after this client opened one 12 minutes before.
    [Fact]
    public async Task DataConnectionFails_AfterOthersWorked()
    {
        var history = new DataConnectionHistory(() => _now);
        history.Succeeded();
        _now += TimeSpan.FromMinutes(12);

        var exception = await RunAsync(2, _ => Fail(Listing, TimeSpan.FromSeconds(30), new TimeoutException("Timed out trying to connect to IP #1"), history: history));

        Assert.Equal(
            "Listing /SIM/CID10/DORES failed after 3 attempts: FTP transport failure while listing /dissemin/publicos/SIM/CID10/DORES on ftp.datasus.gov.br:21: "
            + "Timed out trying to connect to IP #1. The control connection was not reopened during this step. "
            + "This client last opened a data connection to this server 13 min 33 s ago, so a firewall or NAT that blocks the server's passive ports is an unlikely cause, "
            + "unless the network changed since; the server may be slow or overloaded. "
            + "The 3 attempts took 1 min 33 s, waits between them included. "
            + "Attempts 1 to 3 (listing, 30.0 s each): a connection attempt got no answer in time.",
            exception.Message);
    }

    // A data connection that never opened for this client: the hint keeps the firewall as a possible cause.
    [Fact]
    public async Task DataConnectionNeverWorked()
    {
        var history = new DataConnectionHistory(() => _now);

        var exception = await RunAsync(1, _ => Fail(Listing, TimeSpan.FromSeconds(0.01), new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused), history: history));

        // The system's text for a refused connection, in its language, ends with a period or not.
        var refused = new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused).Message;
        Assert.Equal(
            "Listing /SIM/CID10/DORES failed after 2 attempts: FTP transport failure while listing /dissemin/publicos/SIM/CID10/DORES on ftp.datasus.gov.br:21: "
            + (refused.Length > 0 && refused[refused.Length - 1] == '.' ? refused : refused + ".") + " "
            + "The control connection was not reopened during this step. This client has not opened a data connection to this server yet; "
            + "a possible cause is a passive data connection being blocked (for example by a firewall or NAT that lets port 21 through but not the server's passive ports). "
            + "The 2 attempts took 1.0 s, waits between them included. "
            + "Attempts 1 and 2 (listing, 0.0 s each): a connection attempt was refused.",
            exception.Message);
    }

    // A permanent reply is not retried, and its message is the reply's, as before: the attempts
    // before it are counted, not summed up.
    [Fact]
    public async Task PermanentFailure_AfterATransientOne_KeepsItsMessage()
    {
        var exception = await Assert.ThrowsAsync<DatasusRequestRefusedException>(() => Policy(4).RunAsync<int>(
            "Listing /SIM/CID10/DORES",
            "/SIM/CID10/DORES",
            (attempt, _) => attempt == 1
                ? Fail(Connecting, TimeSpan.FromSeconds(30), new TimeoutException("Timed out trying to connect to IP #1"))
                : FtpConnection.Translate(Connecting, null, async () =>
                {
                    await FtpConnection.Expect(Task.FromResult(new FtpReply { Code = "530", Message = "User cannot log in." }), "TYPE I");
                    return 0;
                }),
            CancellationToken.None));

        Assert.Equal("The server answered '530 User cannot log in.' for TYPE I.", exception.Message);
        Assert.Equal(2, exception.Attempts);
        Assert.Equal("530", exception.FtpReplyCode);
    }

    // An IOException whose text the client does not recognize (FluentFTP may change its wording):
    // the summary says neither that the connection was lost nor that it never opened.
    [Fact]
    public async Task UnrecognizedConnectionFailure_IsNeutral()
    {
        var exception = await RunAsync(1, _ => Fail(Connecting, TimeSpan.FromSeconds(0.5), new IOException("Could not connect to the host.")));

        Assert.Equal(
            "Listing /SIM/CID10/DORES failed after 2 attempts: FTP transport failure while connecting to ftp.datasus.gov.br:21: Could not connect to the host. "
            + "The 2 attempts took 2.0 s, waits between them included. "
            + "Attempts 1 and 2 (connecting, 0.5 s each): the connection failed.",
            exception.Message);
    }

    [Fact]
    public async Task OneAttempt_SaysHowLongItTook()
    {
        var exception = await RunAsync(0, _ => Fail(Connecting, TimeSpan.FromSeconds(4.56), new TimeoutException("Timed out trying to connect to IP #1")));

        Assert.Equal(
            "Listing /SIM/CID10/DORES failed after 1 attempt: FTP transport failure while connecting to ftp.datasus.gov.br:21: Timed out trying to connect to IP #1. "
            + "The attempt took 4.6 s.",
            exception.Message);
    }

    // Many retries that fail in turn two ways: the summary keeps the first and the last groups and
    // says which attempts it leaves out, so it stays short whatever MaxRetries is.
    [Fact]
    public async Task ManyAttempts_TheMiddleIsLeftOut()
    {
        var exception = await RunAsync(20, attempt => attempt % 2 == 1
            ? Fail(Connecting, TimeSpan.FromSeconds(1), new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused))
            : Fail(Listing, TimeSpan.FromSeconds(2), new TimeoutException("Timed out trying to read data from the socket stream!")));

        Assert.StartsWith("Listing /SIM/CID10/DORES failed after 21 attempts: FTP transport failure while connecting to ftp.datasus.gov.br:21: ", exception.Message, StringComparison.Ordinal);
        Assert.EndsWith(
            ". The 21 attempts took 8 min 32 s, waits between them included. "
            + "Attempt 1 (connecting, 1.0 s): a connection attempt was refused. "
            + "Attempt 2 (listing, 2.0 s): the server did not answer in time. "
            + "Attempt 3 (connecting, 1.0 s): a connection attempt was refused. "
            + "Attempts 4 to 18 are not shown here. "
            + "Attempt 19 (connecting, 1.0 s): a connection attempt was refused. "
            + "Attempt 20 (listing, 2.0 s): the server did not answer in time. "
            + "Attempt 21 (connecting, 1.0 s): a connection attempt was refused.",
            exception.Message,
            StringComparison.Ordinal);
    }

    // Attempts of the same kind with different durations show the shortest and the longest.
    [Fact]
    public async Task SameFailure_DifferentDurations_ShowsTheRange()
    {
        var exception = await RunAsync(2, attempt => Fail(Connecting, TimeSpan.FromSeconds(attempt * 10), new TimeoutException("Timed out trying to connect to IP #1")));

        Assert.EndsWith(" Attempts 1 to 3 (connecting, 10.0 s to 30.0 s): a connection attempt got no answer in time.", exception.Message, StringComparison.Ordinal);
    }

    // A reply code goes into the summary only as three digits; the server's text never does.
    [Fact]
    public async Task ReplyCodes_OnlyThreeDigitsAreShown()
    {
        var exception = await RunAsync(1, attempt => throw (attempt == 1
            ? new TransientTransportException("421 Too many users, sorry\u202E.", "421") { Step = "connecting" }
            : new TransientTransportException("4x\u0007 odd.", "4x\u0007") { Step = "connecting" }));

        Assert.EndsWith(
            " Attempt 1 (connecting, 0.0 s): the server answered 421. Attempt 2 (connecting, 0.0 s): the server answered with a temporary error.",
            exception.Message,
            StringComparison.Ordinal);
        Assert.DoesNotContain("Too many users", exception.Message.Substring(exception.Message.IndexOf(" The 2 attempts", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    // The inner exception and the reply code stay those of the last failure.
    [Fact]
    public async Task InnerExceptionAndReplyCode_AreTheLastFailures()
    {
        TransientTransportException? last = null;
        var exception = await RunAsync(1, attempt => throw (last = new TransientTransportException($"drop {attempt}", attempt == 1 ? "421" : "425")));

        Assert.Same(last, exception.InnerException);
        Assert.Equal("425", exception.FtpReplyCode);
        Assert.StartsWith("Listing /SIM/CID10/DORES failed after 2 attempts: drop 2. The 2 attempts took 1.0 s", exception.Message, StringComparison.Ordinal);
    }

    // A policy whose clock is the test's, and whose waits move it by 1 s, 2 s, 4 s, ... up to
    // 30 s, as the backoff from 1 s would without its jitter.
    private RetryPolicy Policy(int maxRetries)
    {
        var waits = 0;
        return new RetryPolicy(
            maxRetries,
            TimeSpan.FromSeconds(1),
            (_, _) =>
            {
                _now += TimeSpan.FromSeconds(Math.Min(30, 1 << Math.Min(waits++, 5)));
                return Task.CompletedTask;
            },
            clock: () => _now);
    }

    private Task<DatasusRetriesExhaustedException> RunAsync(int maxRetries, Func<int, Task<int>> attempt) =>
        Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() =>
            Policy(maxRetries).RunAsync("Listing /SIM/CID10/DORES", "/SIM/CID10/DORES", (number, _) => attempt(number), CancellationToken.None));

    // An attempt that takes `duration` on the test's clock and fails in `step` with `failure`, as
    // the transport reports it; `reconnect` runs during it, as when FluentFTP reopens the control connection.
    private Task<int> Fail(FtpStep step, TimeSpan duration, Exception failure, Func<int>? reconnect = null, DataConnectionHistory? history = null)
    {
        var connects = 0;
        return FtpConnection.Translate<int>(
            step,
            () => connects,
            () =>
            {
                _now += duration;
                if (reconnect is not null)
                {
                    connects = reconnect();
                }

                throw failure;
            },
            history);
    }
}
