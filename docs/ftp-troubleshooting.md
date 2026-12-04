# FTP troubleshooting

What `DbSus.Client` does when a connection to the DATASUS FTP server fails or stalls, how long it can take, and what the messages say.

## Two connections

FTP uses two connections: the control connection, to port 21 by default, and a data connection for each listing and each download, to a port the server chooses (passive mode). A failure message names the step (`connecting to`, `listing`, `reading the size and date of`, `opening ... for reading`) with the host and port.

The underlying FTP library reports a failed connection attempt the same way for both connections (for example `Timed out trying to connect to IP #1`, the number being the position of the address tried). So the message says what is known: whether the control connection was reopened during the step and, for listings and downloads, that a blocked passive data connection is a possible cause.

Receiving the server's greeting (`220`) on port 21 shows that the control connection can be opened; it does not show that the passive data ports can be reached.

## What the client does

- **Passive mode only.** For each listing and each download it sends `PASV` and connects to `Host`, on the port of the reply; the address in the reply is ignored, so a server behind NAT that announces a private address still works, and a server that sends its data from another address does not. Over IPv6 it sends `EPSV` instead, which also connects to `Host`. A data connection that times out or is refused is not tried in another mode.
- **IPv4 and IPv6.** The host name's addresses are tried in the order the system's DNS returns them, for the control connection and again for each data connection (see Data connections in [Compatibility](https://github.com/euclydesuchoas/dbsus/blob/main/docs/compatibility.md)).
- **Time.** Each connection attempt waits up to `ConnectTimeout` (30 seconds by default) per address, and every reply on the control connection (the greeting, the login and the reply to each command, such as `SIZE`, `MDTM`, `REST` and the final reply of a listing; `QUIT` when a connection closes) and each read of data wait up to `ReadTimeout` (60 seconds by default). A failed step is retried `MaxRetries` times (4 by default), the connection that failed being discarded, so a server that never answers can take minutes before the exception. Opening a transfer that resumes a partial download has a limit of its own, 5 seconds, from `PASV` to the reply to `RETR`; it includes a reconnection and login that the FTP library makes by itself when it finds the control connection closed, though the file's size and time, asked on the same connection just before, usually meet a closed connection first, outside that limit. When that opening fails with a transient failure, the client tries again on a new connection; once a resumption has failed to open, a later attempt of the same download starts over from the beginning of the file instead, if at most 16 MiB had been received or if it is the last attempt. Like every attempt that goes on with a partial download, that one first checks the file's size and time again.
- **A transfer without its final reply.** A server that sends a file's bytes to the end and closes the data connection, but never sends the final reply (`226`), leaves the connection waiting for it: the next command on that connection first waits, for a while that the FTP library sets, and then goes on. The data is right and nothing fails; only that command is slower. It holds for downloads (the check of the file's size and time after the transfer) and for reading without a download (the next operation on that connection).
- **Settings.** The data connection mode and the address family cannot be changed through `DatasusClientOptions`; `Host`, `Port`, `ConnectTimeout` and `ReadTimeout` can.

To see each failed attempt as it happens, set `OnRetry` and log its `Operation`, `RemotePath`, `FtpReplyCode` and `Exception.Message`.

## Worst case

Calculated from the default options: 5 attempts, with waits of 7.5 to 15 seconds in all between them. The times are for a `Host` with a single address, as the DATASUS server's had in October 2026: `ConnectTimeout` is per address, and each connection tries the addresses in order, so with several, a connection that none of them answers takes `ConnectTimeout` for each.

| What fails | Per attempt | Until the exception |
|---|---|---|
| The control connection (port 21), in any operation, or the data connection never answers | `ConnectTimeout`: 30 s | 2 min 37.5 s to 2 min 45 s |
| The data connection opens, but no listing data arrives | `ReadTimeout` reading (60 s), then `ReadTimeout` waiting for the server's final reply (60 s): 120 s | 10 min 7.5 s to 10 min 15 s |
| The data connection opens, but no download data arrives | `ReadTimeout` (60 s); the client then closes the connection, so there is no wait for a final reply | 5 min 7.5 s to 5 min 15 s |

The second and third rows were measured against a local test server with small timeouts (`ReadTimeout` 300 ms, `InitialRetryDelay` 100 ms), on .NET 10 and .NET Framework 4.8.1. The first row is only calculated, with the same formula (5 times the time per attempt, plus the waits): no test makes a connection that never answers. `ReadTimeout` limits each wait, for a reply or for data, not a whole operation: a download that keeps receiving data slowly is never cut by it.

These waits end at their timeouts, and canceling the token ends them at once (the connection is closed and not reused). This was verified on .NET 10 and .NET Framework 4.8.1; .NET 8 and 9, Mono, Unity and Xamarin were not checked.

In a web request or any call with a deadline, lower `MaxRetries`, `ConnectTimeout` and `ReadTimeout`, and pass a cancellation token that carries the deadline.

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
  - When the attempts run out, `Read` throws `DatasusRetriesExhaustedException`, after the records already returned.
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
- Set `OnRetry` and log each failed attempt (see above).

## A known limit of listings

A listing counts only when the server confirms its end (a `226` reply after the data); one without that confirmation is a transient failure and is not cached.

- **A refused listing.** A listing that the server refuses with a permanent reply (5xx) is not a transient failure: it is a `DatasusRequestRefusedException`, with the code in `FtpReplyCode` and the reply in the message, and it is not retried. FTP uses `550` both for a folder that does not exist and for one that may not be read; in October 2026 the DATASUS server answered `550 Access is denied.` to the listing of one of its folders.
- **The folder of preliminary data.** SIM, SINASC, ESUSNOTIFICA and SINAN have one, and it is the one case in which the client takes a `550` to a listing as "there is no such folder", because that folder is optional. `ListTablesAsync` and `ListNationalTablesAsync` then return the tables of the folder of final data only. When `FindTableAsync` or `FindNationalTableAsync` finds no table, its `FileNotFoundException` says that the folder of preliminary data could not be listed and has the reply, so a folder that may not be read is not hidden. Any other permanent reply to that listing is still a `DatasusRequestRefusedException`.
- **What is not detected.** If the client's read of the listing fails while the server still answers `226`, the client cannot tell, and a partial listing can pass.

For split tables, `FindPartsAsync` reduces the risk: it asks the server directly (`SIZE` and `MDTM`, over the control connection) for the part after the last one listed, continuing until a part is missing, and for the file and its parts when the listing shows none of them. It does not cover what `ListAsync` returns, which is the listing as received (and reused for `ListingCacheDuration`), nor a part missing from the middle of a partial listing, which is reported as a missing part (`FileNotFoundException`) rather than looked up.
