using DbSus.Client.Tests.Fakes;
using Xunit;

namespace DbSus.Client.Tests;

// The real FTP transport (FluentFTP) against a loopback server whose data connections always fail
// (refused, or timed out where the system is slow to refuse): what the messages say, and which
// passive commands FluentFTP sends. They run alone (no other test in parallel): the ports they
// rely on being closed are released ephemeral ports, which another test's listener could take.
[Collection(nameof(RunAlone))]
public sealed class FtpTransportMessageTests : IDisposable
{
    private readonly LoopbackFtpServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _server.Dispose();

    [Fact]
    public async Task ControlConnectionFails_SaysConnectingWithHostAndPort()
    {
        var port = LoopbackFtpServer.ClosedPort();

        using var client = Client(port);

        var exception = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.ListAsync("/X", Ct));

        Assert.Contains($"while connecting to 127.0.0.1:{port}: ", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("passive", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListingDataConnectionFails_SaysListingAndAPossibleCause()
    {
        using var client = Client();

        var exception = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.ListAsync("/X", Ct));

        Assert.StartsWith("Listing /X failed after 1 attempt: ", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"while listing /dissemin/publicos/X on 127.0.0.1:{_server.Port}: ", exception.Message, StringComparison.Ordinal);
        Assert.Contains("The control connection was not reopened during this step. This client has not opened a data connection to this server yet; a possible cause is a passive data connection being blocked", exception.Message, StringComparison.Ordinal);
        Assert.Matches(@"\(for example by a firewall or NAT that lets port [0-9]+ through but not the server's passive ports\)\. The attempt took [0-9]+(\.[0-9])? (s|min)[^.]*\.$", exception.Message);
        Assert.Contains("PASV", _server.Commands);
        Assert.DoesNotContain("EPSV", _server.Commands);
    }

    [Fact]
    public async Task ListingDataConnectionFails_WithoutEpsv_UsesPasv()
    {
        _server.AdvertiseEpsv = false;

        using var client = Client();

        var exception = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.ListAsync("/X", Ct));

        Assert.Contains("a possible cause is a passive data connection being blocked", exception.Message, StringComparison.Ordinal);
        Assert.Contains("PASV", _server.Commands);
        Assert.DoesNotContain("EPSV", _server.Commands);
    }

    // A listing over a data connection works, then the data connections fail: the message says
    // that one opened before, which points away from a firewall that blocks the passive ports.
    [Fact]
    public async Task ListingDataConnectionFails_AfterOneWorked_SaysWhenTheLastOneOpened()
    {
        _server.Listing = [LoopbackFtpServer.FileLine("A.dbc", 10)];
        using var client = Client();
        Assert.Single(await client.ListAsync("/A", Ct));
        _server.Listing = null;

        var exception = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.ListAsync("/B", Ct));

        Assert.Contains($"while listing /dissemin/publicos/B on 127.0.0.1:{_server.Port}: ", exception.Message, StringComparison.Ordinal);
        Assert.Contains("The control connection was not reopened during this step. This client last opened a data connection to this server ", exception.Message, StringComparison.Ordinal);
        Assert.Contains(" ago, so a firewall or NAT that blocks the server's passive ports is an unlikely cause, unless the network changed since; the server may be slow or overloaded.", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("has not opened a data connection", exception.Message, StringComparison.Ordinal);
    }

    // Every attempt fails at the data connection of the listing: the summary groups them, with the
    // step and the kind of failure. The kind depends on the system (refused, or no answer where it
    // is slow to refuse), the durations on the clock: neither is asserted.
    [Fact]
    public async Task ListingDataConnectionFails_AtEveryAttempt_SumsThemUp()
    {
        using var client = Client(maxRetries: 2);

        var exception = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.ListAsync("/X", Ct));

        Assert.StartsWith("Listing /X failed after 3 attempts: ", exception.Message, StringComparison.Ordinal);
        Assert.Contains(" The 3 attempts took ", exception.Message, StringComparison.Ordinal);
        Assert.Matches(
            @", waits between them included\. Attempts? 1 .*\(listing, [^)]*\): (a connection attempt (was refused|got no answer in time)|no connection could be made \(the name did not resolve, or every address failed\))\.$",
            exception.Message);
    }

    // The failure that the real FluentFTP reports for a data connection that cannot be made must be
    // one the client recognizes as a failed connection, by its type and its fixed text (see
    // FtpConnection.IsConnectFailure): a FluentFTP that changes that text fails here, rather than
    // turning the hint and the summary neutral without notice.
    [Fact]
    public async Task ListingDataConnectionFails_TheRealFailureIsRecognizedAsAConnectionThatCouldNotBeMade()
    {
        using var client = Client();

        var exception = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.ListAsync("/X", Ct));

        var transient = Assert.IsType<DbSus.Client.Transport.TransientTransportException>(exception.InnerException);
        var original = transient.InnerException;
        Assert.True(
            transient.Kind is DbSus.Client.Transport.TransientFailureKind.ConnectTimedOut or DbSus.Client.Transport.TransientFailureKind.ConnectRefused
                or DbSus.Client.Transport.TransientFailureKind.ConnectFailed or DbSus.Client.Transport.TransientFailureKind.Unreachable,
            $"FluentFTP {typeof(FluentFTP.AsyncFtpClient).Assembly.GetName().Version} reported {original?.GetType().FullName}: '{original?.Message}', taken as {transient.Kind}.");
        Assert.Equal("listing", transient.Step);
    }

    // The server lists EPSV and refuses it: the client never asks for it (PASVEX sends PASV), so it
    // does not depend on how FluentFTP falls back from EPSV (FluentFTP 55.1.0 stopped falling back
    // to PASV when FEAT lists EPSV).
    [Fact]
    public async Task EpsvListedAndRefused_IsNeverSent()
    {
        _server.RefuseEpsv = true;

        using var client = Client();

        await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.ListAsync("/X", Ct));

        Assert.Equal(["PASV"], _server.Commands.Where(command => command is "EPSV" or "PASV"));
    }

    [Fact]
    // Failed once, in a full run, without a message to go on; on failure it now says when it
    // started and what the port announced as closed was doing.
    public async Task ReadingDataConnectionFails_SaysOpeningForReading()
    {
        var started = DateTime.UtcNow;
        using var client = Client();

        try
        {
            var exception = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.DownloadAsync("/X/A.dbc", Ct));

            Assert.StartsWith("Downloading /X/A.dbc failed after 1 attempt: ", exception.Message, StringComparison.Ordinal);
            Assert.Contains($"while opening /dissemin/publicos/X/A.dbc for reading on 127.0.0.1:{_server.Port}: ", exception.Message, StringComparison.Ordinal);
            Assert.Contains("a possible cause is a passive data connection being blocked", exception.Message, StringComparison.Ordinal);
        }
        catch (Xunit.Sdk.XunitException failure)
        {
            throw new Xunit.Sdk.XunitException($"{failure.Message}{Environment.NewLine}Test started at {started:yyyy-MM-dd HH:mm:ss.fff} UTC; control port {_server.Port}. {await DescribeClosedPortAsync(_server.PassivePort)}", failure);
        }
    }

    // What a new connection to a port that should be closed does now: refused, timed out or connected.
    private static async Task<string> DescribeClosedPortAsync(int port, string name = "the passive port announced as closed")
    {
        var at = DateTime.UtcNow;
        using var probe = new System.Net.Sockets.TcpClient();
        var connect = probe.ConnectAsync(System.Net.IPAddress.Loopback, port);
        var outcome = await Task.WhenAny(connect, Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None)) != connect
            ? "timed out after 2 s"
            : connect.IsFaulted
                ? $"was refused ({(connect.Exception?.InnerException as System.Net.Sockets.SocketException)?.SocketErrorCode})"
                : "connected: something is listening on it";
        return $"Diagnostics at {at:yyyy-MM-dd HH:mm:ss.fff} UTC: {name} was {port}; a new connection to it {outcome}.";
    }

    [Fact]
    // Failed once, in a full run; on failure it says when it started, what the server saw, and
    // what the control port (stopped after login) and the passive port were doing.
    public async Task ControlConnectionReopenedDuringTheStep_DoesNotSingleOutTheDataConnection()
    {
        _server.DropControlConnectionAfterLogin = true;
        var started = DateTime.UtcNow;

        using var client = Client();

        try
        {
            var exception = await Assert.ThrowsAsync<DatasusRetriesExhaustedException>(() => client.ListAsync("/X", Ct));

            Assert.Contains($"while listing /dissemin/publicos/X on 127.0.0.1:{_server.Port}: ", exception.Message, StringComparison.Ordinal);
            Assert.Contains("The control connection was reopened during this step, so the connection attempt that failed may be the control connection or the passive data connection", exception.Message, StringComparison.Ordinal);
        }
        catch (Xunit.Sdk.XunitException failure)
        {
            throw new Xunit.Sdk.XunitException(
                $"{failure.Message}{Environment.NewLine}Test started at {started:yyyy-MM-dd HH:mm:ss.fff} UTC; control connections accepted: {_server.ControlConnections}; commands: [{string.Join(",", _server.Commands)}]."
                + $" {await DescribeClosedPortAsync(_server.Port, "the control port, stopped after login,")} {await DescribeClosedPortAsync(_server.PassivePort)}",
                failure);
        }
    }

    private DatasusClient Client(int? port = null, int maxRetries = 0) => new(new DatasusClientOptions
    {
        Host = "127.0.0.1",
        Port = port ?? _server.Port,
        MaxRetries = maxRetries,
        InitialRetryDelay = TimeSpan.FromMilliseconds(10),
        ConnectTimeout = TimeSpan.FromSeconds(1),
        ReadTimeout = TimeSpan.FromSeconds(5),
    });
}
