# FTP troubleshooting

What `DbSus.Client` does when a connection to the DATASUS FTP server fails or stalls, how long it can take, and what the messages say.

## Two connections

FTP uses two connections: the control connection, to port 21 by default, and a data connection for each listing and each download, to a port the server chooses (passive mode). A failure message names the step (`connecting to`, `listing`, `reading the size and date of`, `opening ... for reading`) with the host and port; when the attempts run out, the message of the exception also sums them up (see Reading the message of exhausted retries, below).

The underlying FTP library reports a failed connection attempt the same way for both connections (for example `Timed out trying to connect to IP #1`, the number being the position of the address tried). So the message says what is known: whether the control connection was reopened during the step and, for listings and downloads, whether a blocked passive data connection is a likely cause, from whether this client had opened a data connection to the server before.

Receiving the server's greeting (`220`) on port 21 shows that the control connection can be opened; it does not show that the passive data ports can be reached.

## What the client does

- **Passive mode only.** For each listing and each download it sends `PASV` and connects to `Host`, on the port of the reply; the address in the reply is ignored, so a server behind NAT that announces a private address still works, and a server that sends its data from another address does not. Over IPv6 it sends `EPSV` instead, which also connects to `Host`. A data connection that times out or is refused is not tried in another mode.
- **IPv4 and IPv6.** The host name's addresses are tried in the order the system's DNS returns them, for the control connection and again for each data connection (see Data connections in [Compatibility](https://github.com/euclydesuchoas/dbsus/blob/main/docs/compatibility.md)).
- **Time.** Each connection attempt waits up to `ConnectTimeout` (30 seconds by default) per address, and every reply on the control connection (the greeting, the login and the reply to each command, such as `SIZE`, `MDTM`, `REST` and the final reply of a listing; `QUIT` when a connection closes) and each read of data wait up to `ReadTimeout` (60 seconds by default). A failed step is retried `MaxRetries` times (4 by default), the connection that failed being discarded, so a server that never answers can take minutes before the exception. Opening a transfer that resumes a partial download has a limit of its own, 5 seconds, from `PASV` to the reply to `RETR`; it includes a reconnection and login that the FTP library makes by itself when it finds the control connection closed, though the file's size and time, asked on the same connection just before, usually meet a closed connection first, outside that limit. When that opening fails with a transient failure, the client tries again on a new connection; once a resumption has failed to open, a later attempt of the same download starts over from the beginning of the file instead, if at most 16 MiB had been received or if it is the last attempt. Like every attempt that goes on with a partial download, that one first checks the file's size and time again.
- **A transfer without its final reply.** A server that sends a file's bytes to the end and closes the data connection, but never sends the final reply (`226`), leaves the connection waiting for it: the next command on that connection first waits, for a while that the FTP library sets, and then goes on. The data is right and nothing fails; only that command is slower. It holds for downloads (the check of the file's size and time after the transfer) and for reading without a download (the next operation on that connection).
- **Settings.** The data connection mode and the address family cannot be changed through `DatasusClientOptions`; `Host`, `Port`, `ConnectTimeout` and `ReadTimeout` can.

To see each attempt that fails and is retried, as it happens, set `OnRetry` and log its `Operation`, `RemotePath`, `FtpReplyCode` and `Exception.Message`. When the attempts run out, the message of the exception sums them up too, without the full text of each one.

## Worst case

Calculated from the default options: 5 attempts, with waits of 7.5 to 15 seconds in all between them. The times are for a `Host` with a single address, as the DATASUS server's had in October 2026: `ConnectTimeout` is per address, and each connection tries the addresses in order, so with several, a connection that none of them answers takes `ConnectTimeout` for each.

| What fails | Per attempt | Until the exception |
|---|---|---|
| The control connection (port 21), in any operation, or the data connection never answers | `ConnectTimeout`: 30 s | 2 min 37.5 s to 2 min 45 s |
| The data connection opens, but no listing data arrives | `ReadTimeout` reading (60 s), then `ReadTimeout` waiting for the server's final reply (60 s): 120 s | 10 min 7.5 s to 10 min 15 s |
| The data connection opens, but no download data arrives | `ReadTimeout` (60 s); the client then closes the connection, so there is no wait for a final reply | 5 min 7.5 s to 5 min 15 s |

The second and third rows were measured against a local test server with small timeouts (`ReadTimeout` 300 ms, `InitialRetryDelay` 100 ms), on .NET 10 and .NET Framework 4.8.1. The first row is only calculated, with the same formula (5 times the time per attempt, plus the waits): no test makes a connection that never answers. `ReadTimeout` limits each wait, for a reply or for data, not a whole operation: a download that keeps receiving data slowly is never cut by it.

These waits end at their timeouts, and canceling the token ends them at once (the connection is closed and not reused). This was verified on .NET 10 and .NET Framework 4.8.1; .NET 8 and 9, Mono, Unity and Xamarin were not checked.

In a web request or any call with a deadline, lower `MaxRetries`, `ConnectTimeout` and `ReadTimeout`, and pass a cancellation token that carries the deadline. In a client that is shared and can stay idle, keep `MaxRetries` at `MaxConnections` or more (see Idle connections, under Behavior, in the [client guide](https://github.com/euclydesuchoas/dbsus/blob/main/docs/client.md)).

## Reading the message of exhausted retries

From 0.1.0-preview.9, the message of `DatasusRetriesExhaustedException` also says how long the attempts took and how each one failed; earlier versions end it with the last failure. The wording is for people and logs, and it may change in any version: to decide what to do, use the type of the exception and `FtpReplyCode`, never the text of the message.

An example, from a server that never answered:

```text
Listing /SIM/CID10/DORES failed after 3 attempts: FTP transport failure while connecting to ftp.datasus.gov.br:21: Timed out trying to connect to IP #1. The 3 attempts took 1 min 33 s, waits between them included. Attempts 1 to 3 (connecting, 30.0 s each): a connection attempt got no answer in time.
```

The message has three parts:

- **The beginning,** as in earlier versions: the operation, the number of attempts and the last failure, with its step, host and port and, for a connection that could not be made, what is known about it (see Two connections, above, and Data connections that worked before, below).
- **The time:** from the start of the first attempt to the end of the last, the waits between them included; reading without a download counts it from the last data received instead, and says so (see Transfers, downloads, reading without a download, and permanent failures, below). With a single attempt (`MaxRetries` = 0) it reads `The attempt took 4.6 s.`
- **The attempts,** when there was more than one. Attempts in a row that were in the same step and failed the same way make one group, with the step, how long each one took (one value with `each`, or the shortest and the longest), and how it failed. The steps are `connecting`, `listing`, `reading the size and date`, `opening the transfer` and `transferring`. Past six groups, the message shows the first three and the last three, and a sentence such as `Attempts 4 to 18 are not shown here.` says which are left out.

The summary of the attempts holds no text from the server or from the FTP library: only the step, the kind of failure, a reply code of three digits and the durations. The full text of each failure is in `OnRetry`, as it happens, and the last one is at the beginning of the message. `InnerException` and `FtpReplyCode` are those of the last failure.

### The kinds of failure

| The message says | What it suggests |
|---|---|
| `a connection attempt got no answer in time` | About `ConnectTimeout` per attempt. In `connecting`, nothing answered: the server is down or overloaded, a firewall drops the packets on the way, or `Host` is wrong. In `listing` or `opening the transfer`, it is the passive data connection that got no answer: see Data connections that worked before, below, for whether a blocked passive connection is the likely cause. |
| `a connection attempt was refused` | About 0 s. In `connecting`, the host answered that nothing listens on that port, or a firewall rejects the connection: check `Port`. In `listing` or `opening the transfer`, it is the passive data connection that was refused: see Data connections that worked before, below, for whether a blocked passive connection is the likely cause. |
| `no connection could be made (the name did not resolve, or every address failed)` | Usually about 0 s: check `Host`, the name resolution (DNS) and the network. |
| `the server or its network could not be reached` | The network has no route to the server. |
| `the server did not answer in time` | About `ReadTimeout`: a command got no reply. In tests against a local server, FluentFTP 55.0.0 on .NET 10 also reported this way a control connection that the server closed or reset in the middle of a command; that is how FluentFTP reports it, and it may change with its version. |
| `the connection was lost` | The connection was reset or closed, by the server or by something on the way. |
| `the connection failed` | The client cannot tell how: the error has a text it does not recognize. The full text is in `OnRetry` and, for the last attempt, at the beginning of the message. |
| `the server answered 421` (or another 4xx code) | A temporary refusal of the server, for example too many connections. |
| `the FTP library failed unexpectedly` | FluentFTP threw an exception that it is not meant to throw. In tests against a local server, FluentFTP 55.0.0 did it for a listing on a control connection that the server closed while it was idle (and, on .NET Framework, for one that the server reset in the middle of a listing); that is how FluentFTP behaves, and it may change with its version. The next attempt takes another connection, and usually works. |
| `the server did not confirm the end of the listing` | The listing came without its final reply (see A known limit of listings, below). |
| `the server's answer could not be read` | The reply to `SIZE` or `MDTM` was not a size or a time. |
| `the resumed transfer did not open in time` | The 5-second limit for opening a transfer that resumes ran out (see Time, above). |
| `no data arrived in time` | A transfer stalled: no data came for `ReadTimeout`. |
| `the transfer ended before the end of the file` | The data connection closed before the size that the server announced. |
| `the server sent more than the size it announced` | The file may have changed on the server during the transfer. |
| `a transient failure` | None of the above. |

### Data connections that worked before

When the last failure is a data connection that could not be made, in a listing or a download, the message says whether this client had opened one to this server before. It ends in one of two ways:

- `This client last opened a data connection to this server 13 min 33 s ago, so a firewall or NAT that blocks the server's passive ports is an unlikely cause, unless the network changed since; the server may be slow or overloaded.`
- `This client has not opened a data connection to this server yet; a possible cause is a passive data connection being blocked (for example by a firewall or NAT that lets port 21 through but not the server's passive ports).`

The first points to the server, the second to the network (see What to check, below). Each `DatasusClient` keeps only the time of its last data connection; a new client has none. A full message of the first kind:

```text
Listing /SIM/CID10/DORES failed after 3 attempts: FTP transport failure while listing /dissemin/publicos/SIM/CID10/DORES on ftp.datasus.gov.br:21: Timed out trying to connect to IP #1. The control connection was not reopened during this step. This client last opened a data connection to this server 13 min 33 s ago, so a firewall or NAT that blocks the server's passive ports is an unlikely cause, unless the network changed since; the server may be slow or overloaded. The 3 attempts took 1 min 33 s, waits between them included. Attempts 1 to 3 (listing, 30.0 s each): a connection attempt got no answer in time.
```

### Transfers, downloads, reading without a download, and permanent failures

- **An attempt that fails in a transfer** is timed from the last data it received, or from its start when none came, and the summary says so: `(transferring, 1 min without data each)`. A transfer that went well for a long time and then dropped shows about 0 s; one that stalled shows about `ReadTimeout`.
- **A download** counts the attempts of its whole call, so the time of them all is the time of the call, its transfers included. Here the first transfer went well for 25 minutes and then stalled, and its resumption stalled too:

  ```text
  Downloading /SIHSUS/200801_/Dados/RDRR2206.dbc failed after 2 attempts: The connection failed during a transfer: No data was received for 60 seconds; the connection was closed. The 2 attempts took 27 min 1 s, waits between them included. Attempts 1 and 2 (transferring, 1 min without data each): no data arrived in time.
  ```

- **Reading without a download (experimental)** counts the failures in a row, and the count starts again once 1 MiB has been read since the last failure (see below). The summary is of those failures, and their time counts from the last data received before the first of them failed. The same 25 minutes and the same two stalls give:

  ```text
  Streaming /SIHSUS/200801_/Dados/RDRR2206.dbc failed after 2 attempts: The connection failed during a transfer: No data was received for 60 seconds; the connection was closed. The 2 attempts took 2 min 1 s, counted from the last data received before the first of them failed, waits between them included. Attempts 1 and 2 (transferring, 1 min without data each): no data arrived in time.
  ```

- **A permanent failure after transient ones** ends the operation at once with `DatasusRequestRefusedException`, whose message is the server's reply, for example `The server answered '530 User cannot log in.' for TYPE I.` `Attempts` counts the attempts, those that failed with transient failures before it included; those failures show only in `OnRetry`.

## Reading without a download (experimental)

What a reader from `OpenStreamingReaderAsync` shows when something goes wrong:

- **Too many readers.** `OpenStreamingReaderAsync` throws `InvalidOperationException` at once, before anything is sent to the server. That happens when `MaxConnections` − 1 of its readers are open already (one, with the default of two), or when `MaxConnections` is 1. The message says how many are open. Dispose a reader that is done, raise `MaxConnections` (at most 4), or download with `OpenReaderAsync`.
- **A file replaced on the server.** Before each transfer of a part opens or resumes, the reader checks the file's size and time again; a change during a transfer that does not drop is not seen.
  - If they changed, `Read` throws `DatasusRemoteFileChangedException`, after the records already returned, with both versions.
  - The opening throws it when the first part changed since the table was found, or when a later part changed so that its header no longer fits the table.
  - The tables of `ListTablesAsync` carry no time: for them, the version expected is the one at the opening, so a change before it is not seen. `FindTableAsync` gives the time.
  - Discard what was read, and open the reader again by path or with the table found again: a table found earlier keeps the version it was found with.
- **A connection that drops.** A transfer that drops, stalls past `ReadTimeout` or ends early resumes on a new connection, with the client's retries and backoff.
  - `OnRetry` reports the attempts of a part's transfer on a background thread. During the opening, those of the listing, of the sizes and times, and of the headers read ahead come from the opening's asynchronous flow.
  - The attempts are counted in a row: the count starts again once 1 MiB has been read since the last failure. A download counts the attempts of its whole call.
  - When the attempts run out, `Read` throws `DatasusRetriesExhaustedException`, after the records already returned; its message sums up the failures in a row (see Reading the message of exhausted retries, above).
  - A reader holds its connection even while the code does not call `Read`, so a connection closed while idle shows the same way. Each such closing costs one attempt: long pauses again and again, with little read between them, can use up the attempts (a known limitation).
- **Resuming.** Some servers or networks may not honor a request to resume a transfer from where it stopped.
  - When the opening of such a resumption fails with a transient failure (its 5-second limit runs out, the connection drops, an FTP 4xx reply), the client tries again. It asks for the file from the beginning instead, dropping the bytes already delivered, when at most 16 MiB had been received, or on the last attempt `MaxRetries` allows. Before that transfer too, it checks the file's size and time. This behavior is covered by tests against simulated servers.
  - A permanent refusal of the request to resume (an FTP 5xx reply) is not retried: the reading ends with `DatasusRequestRefusedException`, from `Read` after the records already returned (`FileNotFoundException` for a 550, as for any request for a file).
  - Downloads do the same (see Time, above): a permanent refusal ends the download with the same exception.

## What to check

- Logging in and changing directory (`CWD`) use only the control connection; a listing or a download also needs a data connection. If, with any FTP client, the first two work but a listing times out, look at the data connection first.
- Try another FTP client, in passive mode, and another network.
- A firewall or NAT has to let through the passive data connections, to the ports the server announces, not only port 21.
- Try without a VPN, and check whether an antivirus or security suite filters FTP traffic.
- Read the durations in the message of the exception: about `ConnectTimeout` per attempt means that nothing answered; about 0 s, a refusal, a name that does not resolve or, in a step other than `connecting`, an idle connection that had been closed (see The kinds of failure, above, and the next item).
- When failures come and go in a client that otherwise works, a wrong `Host` or `Port`, or a firewall that always blocks FTP, is an unlikely cause. Look at these two instead:
  - **The client's own idle connections,** when the failure comes after a pause: one that was closed, or stopped answering, while the client kept it can cost an attempt of the next operation, about 0 s in the first case and about `ReadTimeout` in the second, and with few retries the operation can fail although the server works (see Idle connections, under Behavior, in the [client guide](https://github.com/euclydesuchoas/dbsus/blob/main/docs/client.md)). An attempt that failed in `connecting` is not one of these: it was making a new connection.
  - **The server, or the network on the way to it,** at the time of the failure. Only when the last failure is a data connection that could not be opened does the message say whether this client had opened one before (see Data connections that worked before, above); for any other failure, `connecting` included, compare with the operations that worked.
- In a program that runs for a long time, keep `OnRetry` set, and log it with the time of day, which `DatasusRetryInfo` does not carry. When an attempt fails and a retry works, the operation throws nothing, so only `OnRetry` shows the failure. The last attempt of an operation that gives up does not reach `OnRetry`: log its exception too.

## A known limit of listings

A listing counts only when the server confirms its end (a `226` reply after the data); one without that confirmation is a transient failure and is not cached.

- **A refused listing.** A listing that the server refuses with a permanent reply (5xx) is not a transient failure: it is a `DatasusRequestRefusedException`, with the code in `FtpReplyCode` and the reply in the message, and it is not retried. FTP uses `550` both for a folder that does not exist and for one that may not be read; in October 2026 the DATASUS server answered `550 Access is denied.` to the listing of one of its folders.
- **The folder of preliminary data.** SIM, SINASC, ESUSNOTIFICA and SINAN have one, and it is the one case in which the client takes a `550` to a listing as "there is no such folder", because that folder is optional. `ListTablesAsync` and `ListNationalTablesAsync` then return the tables of the folder of final data only. When `FindTableAsync` or `FindNationalTableAsync` finds no table, its `FileNotFoundException` says that the folder of preliminary data could not be listed and has the reply, so a folder that may not be read is not hidden. Any other permanent reply to that listing is still a `DatasusRequestRefusedException`.
- **What is not detected.** If the client's read of the listing fails while the server still answers `226`, the client cannot tell, and a partial listing can pass.

For split tables, `FindPartsAsync` reduces the risk: it asks the server directly (`SIZE` and `MDTM`, over the control connection) for the part after the last one listed, continuing until a part is missing, and for the file and its parts when the listing shows none of them. It does not cover what `ListAsync` returns, which is the listing as received (and reused for `ListingCacheDuration`), nor a part missing from the middle of a partial listing, which is reported as a missing part (`FileNotFoundException`) rather than looked up.
