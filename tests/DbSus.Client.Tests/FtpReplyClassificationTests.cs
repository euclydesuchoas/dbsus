using System.Net.Sockets;
using DbSus.Client.Transport;
using FluentFTP;
using Xunit;

namespace DbSus.Client.Tests;

public class FtpReplyClassificationTests
{
    [Fact]
    public async Task Expect_550_IsFileNotFound()
    {
        await Assert.ThrowsAsync<FileNotFoundException>(() => FtpConnection.Expect(Reply("550", "Not found"), "/x.dbc"));
    }

    [Fact]
    public async Task Expect_4xx_IsTransientWithTheReplyCode()
    {
        var exception = await Assert.ThrowsAsync<TransientTransportException>(() => FtpConnection.Expect(Reply("421", "Too many connections"), "/x.dbc"));

        Assert.Equal("421", exception.ReplyCode);
    }

    [Fact]
    public async Task Expect_OtherFailure_IsARefusalWithTheReplyCode()
    {
        var exception = await Assert.ThrowsAsync<DatasusRequestRefusedException>(() => FtpConnection.Expect(Reply("530", "Not logged in"), "/x.dbc"));

        Assert.Equal("530", exception.FtpReplyCode);
        Assert.IsAssignableFrom<IOException>(exception);
    }

    [Fact]
    public async Task Translate_PermanentReplyInsideAnOperation_StaysARefusal()
    {
        await Assert.ThrowsAsync<DatasusRequestRefusedException>(() => FtpConnection.Translate(Listing, null, async () =>
        {
            await FtpConnection.Expect(Reply("530", "Not logged in"), "/x.dbc");
            return 1;
        }));
    }

    [Fact]
    public async Task Translate_ConnectTimeoutWhileListing_NamesTheStepAndAPossibleCause()
    {
        var exception = await Assert.ThrowsAsync<TransientTransportException>(() =>
            FtpConnection.Translate<int>(Listing, () => 1, () => throw new TimeoutException("Timed out trying to connect to IP #1")));

        Assert.Equal(
            "FTP transport failure while listing /dissemin/publicos/X on ftp.example:21: Timed out trying to connect to IP #1. "
            + "The control connection was not reopened during this step. This client has not opened a data connection to this server yet; "
            + "a possible cause is a passive data connection being blocked "
            + "(for example by a firewall or NAT that lets port 21 through but not the server's passive ports).",
            exception.Message);
        Assert.Equal("listing", exception.Step);
        Assert.Equal(TransientFailureKind.ConnectTimedOut, exception.Kind);
    }

    // A data connection opened 12 minutes before (by the history's clock): the hint points away
    // from the network, and says how long ago.
    [Fact]
    public async Task Translate_ConnectTimeoutWhileListing_AfterADataConnectionWorked_SaysWhenAndPointsToTheServer()
    {
        var now = TimeSpan.FromHours(1);
        var history = new DataConnectionHistory(() => now);
        history.Succeeded();
        now += TimeSpan.FromMinutes(12) + TimeSpan.FromSeconds(3);

        var exception = await Assert.ThrowsAsync<TransientTransportException>(() =>
            FtpConnection.Translate<int>(Listing, () => 1, () => throw new TimeoutException("Timed out trying to connect to IP #1"), history));

        Assert.Equal(
            "FTP transport failure while listing /dissemin/publicos/X on ftp.example:21: Timed out trying to connect to IP #1. "
            + "The control connection was not reopened during this step. This client last opened a data connection to this server 12 min 3 s ago, "
            + "so a firewall or NAT that blocks the server's passive ports is an unlikely cause, unless the network changed since; "
            + "the server may be slow or overloaded.",
            exception.Message);
    }

    [Fact]
    public async Task Translate_ControlConnectionReopened_AfterADataConnectionWorked_SaysBoth()
    {
        var history = new DataConnectionHistory(() => TimeSpan.FromSeconds(10));
        history.Succeeded();
        var connects = 1;

        var exception = await Assert.ThrowsAsync<TransientTransportException>(() =>
            FtpConnection.Translate<int>(Listing, () => connects, () =>
            {
                connects++;
                throw new TimeoutException("Timed out trying to connect to IP #1");
            }, history));

        Assert.EndsWith(
            "The control connection was reopened during this step, so the connection attempt that failed may be the control connection or the passive data connection. "
            + "This client last opened a data connection to this server 0.0 s ago, so a firewall or NAT that blocks the server's passive ports is an unlikely cause, "
            + "unless the network changed since; the server may be slow or overloaded.",
            exception.Message,
            StringComparison.Ordinal);
    }

    // The history matters only where the step has a data connection.
    [Fact]
    public async Task Translate_ConnectFailureWhileConnecting_AfterADataConnectionWorked_HasNoHint()
    {
        var history = new DataConnectionHistory(() => TimeSpan.Zero);
        history.Succeeded();

        var exception = await Assert.ThrowsAsync<TransientTransportException>(() =>
            FtpConnection.Translate<int>(FtpStep.Connecting("ftp.example", 21), null, () => throw new TimeoutException("Timed out trying to connect to IP #1"), history));

        Assert.Equal("FTP transport failure while connecting to ftp.example:21: Timed out trying to connect to IP #1", exception.Message);
        Assert.Equal("connecting", exception.Step);
    }

    // The kind comes from the type of the failure (and FluentFTP's fixed text for its connect
    // failures), never from the server's text.
    [Fact]
    public async Task Translate_TellsTheKindOfFailure()
    {
        Assert.Equal(TransientFailureKind.ConnectRefused, await KindOf(new SocketException((int)SocketError.ConnectionRefused)));
        Assert.Equal(TransientFailureKind.ConnectTimedOut, await KindOf(new SocketException((int)SocketError.TimedOut)));
        Assert.Equal(TransientFailureKind.Unreachable, await KindOf(new SocketException((int)SocketError.HostUnreachable)));
        Assert.Equal(TransientFailureKind.ConnectionLost, await KindOf(new SocketException((int)SocketError.ConnectionReset)));
        Assert.Equal(TransientFailureKind.ConnectionLost, await KindOf(new SocketException((int)SocketError.ConnectionAborted)));
        Assert.Equal(TransientFailureKind.OtherConnectionFailure, await KindOf(new SocketException((int)SocketError.AddressNotAvailable)));
        Assert.Equal(TransientFailureKind.ConnectFailed, await KindOf(new IOException("Failed to connect to host.")));

        // Text that the client does not recognize, such as a new wording of FluentFTP: neutral.
        Assert.Equal(TransientFailureKind.OtherConnectionFailure, await KindOf(new IOException("Unable to read data from the transport connection.")));
        Assert.Equal(TransientFailureKind.OtherConnectionFailure, await KindOf(new IOException("Could not connect to the host (a wording the client does not know).")));
        Assert.Equal(TransientFailureKind.NoAnswer, await KindOf(new TimeoutException("Timed out trying to read data from the socket stream!")));
        Assert.Equal(TransientFailureKind.ConnectTimedOut, await KindOf(new TimeoutException("Timed out trying to connect to IP #1")));

        static async Task<TransientFailureKind> KindOf(Exception failure) =>
            (await Assert.ThrowsAsync<TransientTransportException>(() => FtpConnection.Translate<int>(Listing, null, () => throw failure))).Kind;
    }

    // A 4xx reply inside a step leaves with the step and its kind.
    [Fact]
    public async Task Translate_TransientReplyInsideAStep_NamesTheStep()
    {
        var exception = await Assert.ThrowsAsync<TransientTransportException>(() => FtpConnection.Translate(Listing, null, async () =>
        {
            await FtpConnection.Expect(Reply("421", "Too many connections"), "/x.dbc");
            return 1;
        }));

        Assert.Equal("listing", exception.Step);
        Assert.Equal(TransientFailureKind.Reply, exception.Kind);
        Assert.Equal("421", exception.ReplyCode);
    }

    [Fact]
    public void DataConnectionHistory_IsEmptyUntilASuccess_ThenCountsFromTheLast()
    {
        var now = TimeSpan.FromSeconds(5);
        var history = new DataConnectionHistory(() => now);

        Assert.Null(history.SinceLastSuccess());

        history.Succeeded();
        now += TimeSpan.FromSeconds(30);
        history.Succeeded();
        now += TimeSpan.FromSeconds(2);

        Assert.Equal(TimeSpan.FromSeconds(2), history.SinceLastSuccess());
    }

    [Fact]
    public async Task Translate_ControlConnectionReopenedDuringTheStep_SaysEitherConnectionMayHaveFailed()
    {
        var connects = 1;

        var exception = await Assert.ThrowsAsync<TransientTransportException>(() =>
            FtpConnection.Translate<int>(Listing, () => connects, () =>
            {
                connects++;
                throw new TimeoutException("Timed out trying to connect to IP #1");
            }));

        Assert.Contains("The control connection was reopened during this step, so the connection attempt that failed may be the control connection or the passive data connection", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Translate_ReadTimeout_HasNoConnectionHint()
    {
        var exception = await Assert.ThrowsAsync<TransientTransportException>(() =>
            FtpConnection.Translate<int>(Listing, () => 1, () => throw new TimeoutException("Timed out trying to read data from the socket stream!")));

        Assert.Equal("FTP transport failure while listing /dissemin/publicos/X on ftp.example:21: Timed out trying to read data from the socket stream!", exception.Message);
    }

    [Fact]
    public async Task Translate_ConnectFailureWhileConnecting_HasNoPassiveHint()
    {
        var exception = await Assert.ThrowsAsync<TransientTransportException>(() =>
            FtpConnection.Translate<int>(FtpStep.Connecting("ftp.example", 21), null, () => throw new TimeoutException("Timed out trying to connect to IP #1")));

        Assert.Equal("FTP transport failure while connecting to ftp.example:21: Timed out trying to connect to IP #1", exception.Message);
    }

    private static FtpStep Listing => FtpStep.Listing("/dissemin/publicos/X", "ftp.example", 21);

    private static Task<FtpReply> Reply(string code, string message) => Task.FromResult(new FtpReply { Code = code, Message = message });
}
