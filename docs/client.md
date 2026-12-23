# Downloading from DATASUS with DbSus.Client

`DbSus.Client` reads from the DATASUS FTP server: directory listings, file size and date, the parts of a split table, headers without a full download, and resumable, verified downloads with an optional cache.

## A tour

```csharp
using System;
using System.Threading;
using DbSus.Client;

// Thread-safe: one instance can be shared, e.g. services.AddSingleton(client).
await using var client = new DatasusClient(new DatasusClientOptions { CacheDirectory = "datasus-cache" });
using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));   // every method takes a token
var token = timeout.Token;

// Directory listing (names, sizes; reused for ListingCacheDuration, 10 minutes by default).
var entries = await client.ListAsync("/SIHSUS/200801_/Dados", token);

// Exact size and modification time (UTC) of one file.
var info = await client.GetInfoAsync("/SIHSUS/200801_/Dados/RDRR2206.dbc", token);

// The parts of a split table, from the server's listing, checked by asking for the part after the last one.
var parts = await client.FindPartsAsync("/SIASUS/200801_/Dados/PAMG2407.dbc", token);

// Schema and record count from the first few kilobytes, without downloading the file.
var header = await client.ReadHeaderAsync("/CNES/200508_/Dados/LT/LTRR0610.dbc", token);

// Download to a local path (a cache entry here), reused while the size and time the server gives on each call are unchanged.
string local = await client.DownloadAsync("/SIHSUS/200801_/Dados/RDRR2206.dbc", token);

// Every part of SIA-PA MG 2024-07, downloaded once, then read as one table.
using var reader = await client.OpenReaderAsync("/SIASUS/200801_/Dados/PAMG2407.dbc", cancellationToken: token);
```

## By dataset, state and period

For 112 file types, `DatasusCatalog` builds the path, and the client finds, lists and opens the table, from a dataset, a state and a period:

```csharp
using System;
using DbSus.Client;

await using var client = new DatasusClient(new DatasusClientOptions { CacheDirectory = "datasus-cache" });

// The path, built without reaching the server: /SIHSUS/200801_/Dados/RDRR2206.dbc
string path = DatasusCatalog.SihSus.RD.GetPath(DatasusUf.RR, DatasusPeriod.OfMonth(2022, 6));

// The table on the server: its files with exact sizes and times, and whether it is preliminary.
DatasusTableInfo table = await client.FindTableAsync(DatasusCatalog.Sim.DO, DatasusUf.RR, DatasusPeriod.OfYear(2025));

// What the folder lists, one entry per table.
var year = await client.ListTablesAsync(DatasusCatalog.Cnes.LT, DatasusPeriod.OfMonth(2024, 1), DatasusPeriod.OfMonth(2024, 12), DatasusUf.RR);

// Final data only; preliminary data is opened from a table found first: client.OpenReaderAsync(table).
using var reader = await client.OpenReaderAsync(DatasusCatalog.SiaSus.PA, DatasusUf.MG, DatasusPeriod.OfMonth(2024, 7));
```

- The catalog checks the shape of a request (a month for a monthly dataset, a real state), never whether the file exists.
- `OpenReaderAsync(dataset, uf, period)` opens final data only; `FindTableAsync` looks in the folder of final data and then in the folder of preliminary data, and says which.
- `ListTablesAsync` shows what the directory listing shows, which can be incomplete or out of date; `FindTableAsync` asks the server for the file itself.
- SIM-DO, SINASC-DN, PCE and RESP also have one file per year for the whole country, with methods of its own: `GetNationalPath`, `FindNationalTableAsync`, `ListNationalTablesAsync` and `OpenNationalReaderAsync` (final data only). Such a table has no state (`DatasusTableInfo.Uf` is `null`), and the methods by state never return it.
- Another 69 (every one of SINAN, SIM-DOFET and PO among them) have a file for the whole country and none by state: they are reached with the same methods, and the methods by state fail for them with `ArgumentException`.
- Some SINAN file types have files in the folder of preliminary data only: for them `OpenNationalReaderAsync` fails, and the table is found with `FindNationalTableAsync` and opened by choice. One, INFL, has no known file in either folder: the catalog has it because the DATASUS website lists it, the methods find no table, and the `FileNotFoundException` says that no file of it was known. Which file types these are is in the paths guide linked below.
- A table of SIASUS-BI of a large state is in numbered parts (`BIMG2312_1.dbc`, `BIMG2312_2.dbc`), sometimes beside a file without a number. The methods that take a dataset read the numbered parts as one table and leave that file aside; `FindPartsAsync` and `OpenReaderAsync` with a path know lettered parts only, and for them each of those names is a file of its own.

The file types, their folders and names, and what the catalog leaves out are in [DATASUS paths and file names](https://github.com/euclydesuchoas/dbsus/blob/main/docs/datasus-paths.md).

## Reading without a download

**Experimental (DBSUS001):** `OpenStreamingReaderAsync` and `OpenNationalStreamingReaderAsync` are experimental. A call to them does not compile until the diagnostic DBSUS001 is suppressed, and their API and their behavior may change in a minor version. How to suppress it, and when the feature becomes stable, are in [experimental features](https://github.com/euclydesuchoas/dbsus/blob/main/docs/experimental.md). The other methods of the client do not use it.

The examples below compile only with DBSUS001 suppressed, for example in the project file (or with `#pragma warning disable DBSUS001` around the calls):

```xml
<PropertyGroup>
  <NoWarn>$(NoWarn);DBSUS001</NoWarn>
</PropertyGroup>
```

`OpenStreamingReaderAsync` reads a table straight from the server, as it arrives, without writing it to disk. Use it when there is no disk to spare for the file, or to start on the first records before the whole file has arrived. It does not speed up the transfer: it reads the file over one connection, as a download does.

```csharp
using System;
using DbSus.Client;

// MaxConnections must be 2 or more: the reader holds one connection while it is open.
await using var client = new DatasusClient(new DatasusClientOptions { MaxConnections = 2 });

// A table found first is opened without listing its folder again.
DatasusTableInfo table = await client.FindTableAsync(DatasusCatalog.SiaSus.PA, DatasusUf.MG, DatasusPeriod.OfMonth(2024, 7));
try
{
    using var reader = await client.OpenStreamingReaderAsync(table);
    long count = 0;
    while (reader.Read())   // blocks the thread while it waits for the server
    {
        count++;
    }

    // Only now, after Read returned false, are the checksums of every part confirmed.
    Console.WriteLine($"{count} records");
}
catch (DatasusRemoteFileChangedException)
{
    // The file was replaced on the server while it was read: discard what was read, find the table
    // again (the one found earlier keeps the version it was found with) and open it again.
}
```

- **Five ways to open.**
  - `OpenStreamingReaderAsync(request)` takes a `DatasusFileRequest`, by path or by table, as the two that follow, with who receives the progress of that call (see "Following the progress of one call" below).
  - `OpenStreamingReaderAsync(path)` takes the path of any part, or of the unsplit name. Like `FindPartsAsync`, it lists the folder on the server to find the other parts; in the largest folders that listing runs to a few megabytes.
  - `OpenStreamingReaderAsync(table)` takes a `DatasusTableInfo` found earlier (`FindTableAsync`, `FindNationalTableAsync`, `ListTablesAsync`, `ListNationalTablesAsync`) and reads exactly its parts, without listing the folder again. It is the way to read preliminary data.
  - `OpenStreamingReaderAsync(dataset, uf, period)` and `OpenNationalStreamingReaderAsync(dataset, period)` find the table in the folder of final data as `OpenReaderAsync(dataset, uf, period)` and `OpenNationalReaderAsync` do, with the same exceptions, and read it as the overload that takes a table does. They open final data only.
  - The tables of `ListTablesAsync` and `ListNationalTablesAsync` carry no time, so the version a reader expects of them is the one on the server when it opens. To detect a change since the table was found, find it with `FindTableAsync` or `FindNationalTableAsync`.

```csharp
using System;
using DbSus.Client;

await using var client = new DatasusClient(new DatasusClientOptions { MaxConnections = 2 });

// The final table of one state and period, found as OpenReaderAsync finds it, read as it arrives.
using var reader = await client.OpenStreamingReaderAsync(DatasusCatalog.SiaSus.PA, DatasusUf.MG, DatasusPeriod.OfMonth(2024, 7));
long count = 0;
while (reader.Read())
{
    count++;
}

Console.WriteLine($"{count} records");
```

- **The reader.** Every form returns a `DbfReader` positioned before the first record, after every part's header has been read and checked.
  - `Read` blocks the calling thread while it waits for the server, and `ReadAsync` completes synchronously, as `Read` does.
  - The reader is not thread-safe, except that `Dispose` may be called from another thread to stop a waiting `Read`.
  - Failures of the opening come from the method that opens. Once the reader is open, every failure comes from `Read`, after the records already returned.
- **Tables in several parts** are read in order, as one table. To compare the schemas before any record, the opening reads ahead the header of each part after the first. A table of several parts therefore takes about one more connection and login per part after the first.
- **One connection per reader.** A reader holds one place among the client's connections for its whole life, until it is disposed, has read its last part, or has failed for good. Once it is disposed or has read its last part, it no longer counts among the readers the client allows, at once; a transfer of it still under way is closed without waiting for the server, and its place among the connections is free once that is done. If the client was disposed before, its connection is closed instead of going back to the client, and then the last `Read` and the reader's `Dispose` can wait for the server's reply to the closing (`QUIT`), up to `ReadTimeout`. After a checksum failure, it holds that place until it is disposed. After its cancellation token is canceled, if the transfer of the part being read already had every byte when it saw the cancellation, the reader holds that place, and keeps counting among the readers the client allows, until it is disposed; disposing it lets both go. The connection in that place changes along the way: after the headers read ahead, and at each resumption.
  - At most `MaxConnections` − 1 readers are open at a time (one, with the default of two), so that a connection stays free for listings and sizes.
  - One more fails at once with `InvalidOperationException`, before anything is sent to the server.
  - With `MaxConnections` = 1, no reader can be opened.
- **The cancellation token holds for the life of the reader**, not only for the opening. Canceling it makes a `Read` that waits for the server throw `OperationCanceledException` at once. Records already decompressed in memory may still be returned first; after them, every `Read` throws. A token with a short deadline, meant for the opening, also cancels the reading.
- **Retries.** A transfer that drops or stalls resumes on a new connection, with the client's retries and backoff (`MaxRetries`), once the file's size and time on the server have been checked again.
  - The reader counts its attempts in a row: the count starts again once 1 MiB has been read since the last failure. A download counts the attempts of its whole call.
  - `OnRetry` reports the retries of a part's transfer on a background thread, never on the thread that calls `Read`; the first part's transfer starts during the opening, so its retries run there too. During the opening, the retries of the listing, of the sizes and times, and of the headers read ahead run in the opening's asynchronous flow, not necessarily on the thread that called it.
  - The reader's work in the background runs on threads of the thread pool.
- **Threads.** `Read` blocks the thread that calls it, and the reader moves its transfers forward in the background on threads of the thread pool. While it opens, each reader takes more than one thread of the pool at a time; while it reads, its transfer needs threads of the pool too.
  - With the thread pool at its defaults, that can only delay the opening or the reading, since the pool adds threads, but the delay can reach seconds. In a test against a local server that shares the same pool, the slowest opening on .NET Framework 4.8.1, limited to two cores with other work on them, took up to about 10 s; on .NET 10, in the same conditions, less than 0.4 s.
  - With a fixed cap on the pool's threads (`ThreadPool.SetMaxThreads`), a call that blocks on the opening from a thread of the pool (`GetAwaiter().GetResult()`, `Wait()`, `Result`), or reads made from threads of the pool (a loop of `Read` inside `Task.Run`, for example), can stay stopped, without any exception, until threads of the pool are free again.
  - Use `await` for the opening, and read from a thread outside the thread pool:

```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using DbSus.Client;

await using var client = new DatasusClient(new DatasusClientOptions { MaxConnections = 2 });
using var reader = await client.OpenStreamingReaderAsync(DatasusCatalog.SiaSus.PA, DatasusUf.MG, DatasusPeriod.OfMonth(2024, 7));

// LongRunning asks for a thread of its own, outside the pool; a new Thread does it too. Task.Run would not.
long count = await Task.Factory.StartNew(
    () =>
    {
        long records = 0;
        while (reader.Read())
        {
            records++;
        }

        return records;
    },
    CancellationToken.None,
    TaskCreationOptions.LongRunning,
    TaskScheduler.Default);

Console.WriteLine($"{count} records");
```

- **Integrity.** Each part's CRC-32 is checked when that part has been read to its end, so the records are confirmed only when `Read` returns `false`; disposing the reader earlier skips the check.
  - Nothing is written to disk: the cache (`CacheDirectory`) and the temporary folder are not used, and `VerifyOnDownload` does not apply.
  - When loading into a database, commit only after `Read` returned `false` (see "Integrity is confirmed only at the end" in the [reading guide](https://github.com/euclydesuchoas/dbsus/blob/main/docs/reading.md)).
- **A file replaced on the server while it is read.** DATASUS republishes files from time to time. The reader checks each part's size and time before each of its transfers opens or resumes; a change during a transfer that does not drop is not seen.
  - A part found changed makes `Read` throw `DatasusRemoteFileChangedException`, with both versions (`Expected`, `Current`).
  - The opening throws it instead when the first part changed, or when a later part changed so that its header no longer fits the table.
  - The records already returned are from the earlier version: discard them. To read the new version, open the reader again by path, or with the table found again (`FindTableAsync`). A table found earlier keeps the size and time it was found with, so opening it again fails the same way.
- **A slow consumer.** A reader holds its place among the connections while it is open, even while the code does not call `Read`. If the server, or a device on the network, closes an idle connection, the reading resumes on its own, and that costs one attempt of `MaxRetries`. Since the count starts again only after 1 MiB has been read, long pauses again and again, with little read between them, can use up the attempts, and then `Read` throws: a known limitation. No limit is promised on how long a reader may wait between reads.
- **Disposing the client** lets a transfer in progress go on to the end of its part; the next part, or a resumption, makes `Read` throw `ObjectDisposedException`.
- **Dispose the reader when done.** A reader that is not disposed keeps its place among the connections, and its place among the readers the client allows, until it reads its last part or fails for good; after a checksum failure, or after a cancellation that found the transfer of the part being read with every byte, until it is disposed. Disposing the client does not free them, since a transfer in progress goes on.
- **Stopping a `Read` that waits for the server.**
  - Cancel the token given at opening: the `Read` throws `OperationCanceledException`, and so does every later one. If the transfer of the part being read already had every byte when it saw the cancellation, the reader keeps its place among the connections, and among the readers the client allows, until it is disposed; disposing it always lets both go. Dispose the reader after a cancellation too.
  - Or dispose the reader from another thread: the `Read` throws `ObjectDisposedException`, and the reader can no longer be used.
  - Either way, a transfer that has not delivered every byte yet is stopped, and its connection closed. Disposing the reader also closes a transfer that has every byte but has not ended yet.
- **Memory:** a buffer of about 1 MiB for each part read so far, held until the reader is disposed, on the managed heap.

## Following the progress of one call

`OpenReaderAsync`, `OpenStreamingReaderAsync` and `DownloadAsync` also take a `DatasusFileRequest`: what to read, the read options, and who receives the progress of that call alone, even on a client shared by the whole application.

```csharp
using System;
using DbSus.Client;

await using var client = new DatasusClient(new DatasusClientOptions { CacheDirectory = "datasus-cache" });

// By path, or by a table found first: new DatasusFileRequest(table).
var request = new DatasusFileRequest("/SIASUS/200801_/Dados/PAMG2407.dbc")
{
    Progress = new Progress<DatasusProgressInfo>(info =>
        Console.WriteLine($"{info.RemotePath}: {info.Stage}, {info.BytesDone:N0} of {info.TotalBytes:N0} bytes")),
};

using var reader = await client.OpenReaderAsync(request);
```

- **What a report says.** `Operation` (for people to read), `RemotePath`, `Stage`, `BytesDone`, `TotalBytes` and `ResumedAt`. A table of several parts reports part by part, each with its own path and size; the sizes of all of them are in `DatasusTableInfo.Parts`.

| `Stage` | When | `BytesDone` counts |
|---|---|---|
| `Downloading` | The file is being downloaded, to the cache or to the temporary folder. | The bytes of the local file, those of a resumed partial file included. |
| `Verifying` | The downloaded `.dbc` is being checked (`VerifyOnDownload`). | The bytes of the local file read so far. The last one is reported only when the check passes. |
| `FromCache` | The file came from the cache, without a transfer. | Every byte: one report. |
| `Streaming` | The file is being read without a download. | The bytes received from the server, up to about 1 MiB ahead of what the reader has consumed. |

- **`ResumedAt`** is the byte the transfer under way asked the server to start from, above 0 only when it resumes: after a failure in this call, or from the partial download of an earlier one. It is 0 for any transfer from the start, and when nothing is transferred, as in a download that finds every byte there already. Reading without a download, a later part starts with `ResumedAt` at 0 and `BytesDone` past its header, which was read ahead at the opening: its transfer starts from byte 0, and drops those bytes.
- **`BytesDone` can go back in a download**, to 0, when it starts over: the file changed on the server (`TotalBytes` then changes too), a resumption could not open, or the check failed. A table republished while it is downloaded reports its parts again. Reading without a download it never goes back: bytes read again are dropped, and not counted.
- **How often.** At the start of each transfer and of each check, when a file reaches its size, and in between at most once every 250 ms, however fast the link is.
- **On which thread.** `Report` is called on the thread that moves the operation forward, usually one of the thread pool, one report at a time and in order. Reading without a download, that is always a thread of the pool, never the one that calls `Read`, and a report can arrive just after the reader is disposed. `Report` holds up the transfer while it runs, and with a cache also another call for the same file, so keep it short. `Progress<T>`, as in the example, instead posts each report to the context it was created in or to the pool: reports can then arrive out of order, and after the call has ended. Write a class of your own that implements `IProgress<DatasusProgressInfo>` when the order matters.
- **Its exceptions are ignored,** as those of `OnRetry`: the operation goes on.
- **Two calls for the same file, with a cache.** The second waits for the entry that the first is downloading, without any report while it waits, and receives one `FromCache` at the end. If the first fails, the second goes on to download, and reports that.
- **`DownloadAsync` gives back one file and reads no record,** so a request with a table or with read options fails with `ArgumentException`, before anything is sent, rather than leaving them aside in silence. Make a request by path for each of `DatasusTableInfo.Parts`.
- **From a dataset, a state and a period,** find the table first (`FindTableAsync`, `FindNationalTableAsync`), and make the request with it.

## Behavior

- **Paths** are relative to `/dissemin/publicos` (`RootPath`). URLs, `..`, backslashes and names that are invalid on Windows or Linux are rejected, with `ArgumentException`, before anything is sent; so are control characters, invisible format and line separator characters (shown as `\uXXXX` in the message), and `%` and `;`, which the FTP library refuses in a path. `RootPath` is checked with the same rules when the client is created: one that is not acceptable makes the constructor throw `ArgumentException`, whose message says why. No command sent to the server ever holds a line break.
- **Connections:** at most two by default (`MaxConnections`, four at most), to be gentle with the server; the limit applies per instance.
  - **Idle connections.** To spare logins, the client keeps connections open between operations, for as long as it lives: it does not close one for being idle, and does not test it before using it again. An operation that takes one that the server, or a device on the network, closed in the meantime usually spends an attempt finding out, at once. One that stopped answering without being closed takes longer: measured against a local server, on .NET 10 and .NET Framework 4.8.1, the attempt lasted the whole `ReadTimeout` (60 seconds by default), and discarding the connection added no wait to it. It can end sooner, if the operating system gives up on the connection first. The next attempt takes another connection, which can be another idle one. So with `MaxRetries` lower than `MaxConnections` (0 or 1, with the default of two connections), the first operation after a pause can fail although the server works; and even with enough retries, two connections that stopped answering take two minutes at the default `ReadTimeout`, which a deadline of the caller may not allow. What to check when failures come and go is in [FTP troubleshooting](https://github.com/euclydesuchoas/dbsus/blob/main/docs/ftp-troubleshooting.md).
  - **Disposing the client** closes the connections it keeps, one after the other: on each that still looks open it sends `QUIT` and waits for the reply, up to `ReadTimeout`. So each idle connection that stopped answering can hold `Dispose`, and `DisposeAsync` too, for the whole `ReadTimeout`: two of them, two minutes at the default. That wait comes from disposing the client; an idle connection discarded after its failed attempt, as above, gets no `QUIT` and adds none. An operation that waits for a connection then fails at once with `ObjectDisposedException`, without connecting, and so does one that needs a new connection later, to retry; one that is opening a new connection at that moment fails the same way as soon as the connection is made, and closes it unused; an operation under way on a connection goes on to its end.
  - **A connection closed by force** (on a cancellation, a timeout or a limit that ran out) opens no other: a call that the FTP library would answer by reconnecting fails instead, as a transient failure, and is retried on a new connection.
- **Timeouts:** `ConnectTimeout` (30 seconds by default) limits each connection attempt, and `ReadTimeout` (60 seconds by default) each wait for the server: every reply on the control connection (the greeting, the login and the reply to each command, such as `SIZE`, `MDTM`, `REST` and the final reply of a listing; `QUIT` when a connection closes) and each read of data. It limits each wait, not a whole operation: a transfer that keeps receiving data, however slowly, is never cut by it. A lower `ReadTimeout` finds a stalled transfer sooner, and also leaves a slow server less time to answer each command. The worst cases are in [FTP troubleshooting](https://github.com/euclydesuchoas/dbsus/blob/main/docs/ftp-troubleshooting.md).
- **Retries:** transient failures (dropped connections, timeouts, FTP 4xx replies, truncated transfers) are retried up to `MaxRetries` times (4 by default), each time on another connection.
  - **Never retried:** a missing file (FTP 550), and a request that the server refuses with a permanent reply (FTP 5xx), a listing refused with 550 included.
  - **Waits:** the nominal wait starts at `InitialRetryDelay` (1 second by default) and doubles each time, up to 30 seconds; each actual wait is a random fraction, between half and all, of the nominal one.
  - **Unexpected exceptions from the FTP library:** an exception that the FTP library (FluentFTP) is not meant to throw counts as a transient failure. FluentFTP 55.0.0 throws a `NullReferenceException` from a listing whose control connection the server has closed without notice. If it persists, it is the inner exception of the `DatasusRetriesExhaustedException`; the type of the inner exception is not part of the contract (see "Deciding what to do" below).
  - **Logging:** set `OnRetry`. Before each wait, it receives a description of the operation (for people to read), the remote path, the attempt that failed, the wait, the failure and its FTP reply code; its exceptions are ignored. When the attempts run out, the message of `DatasusRetriesExhaustedException` sums them up, without the full text of each failure (from 0.1.0-preview.9; how to read it is in [FTP troubleshooting](https://github.com/euclydesuchoas/dbsus/blob/main/docs/ftp-troubleshooting.md)).
- **Downloads** resume after a dropped connection, restart from zero if the file changed on the server, and are verified (CRC-32) before being used or cached (`VerifyOnDownload`). Opening a transfer that resumes has a limit of its own, 5 seconds; past it the attempt counts as a transient failure. That time includes a reconnection and login that the FTP library makes by itself when it finds the control connection closed; the file's size and time, asked on the same connection just before, usually meet a closed connection first, outside that limit. Only after a resumption failed to open does a later attempt of the same call start over from the beginning instead: when at most 16 MiB had been received, or on the last attempt `MaxRetries` allows; otherwise it resumes again. That attempt, like every one that goes on with a partial download, first checks the file's size and time again, and a file that changed is downloaded again in its new version. A failure in the middle of a transfer that opened never makes a download start over. Even with a cache, `DownloadAsync`, and opening by path or by dataset, first ask the server for the file's size and time, to detect republished files, so while the server cannot be reached even a file already in the cache fails, after the retries. `OpenReaderAsync` with a table found by `FindTableAsync` or `FindNationalTableAsync` uses the size and time found then; only the check of the parts before the last, in a table of several parts (below), asks the server again.
- **Nothing is read before the download ends.** `OpenReaderAsync` and `OpenNationalReaderAsync` download the file, or every part of the table, one after the other, to the cache or to the temporary folder, and only then open the reader. Every part of the table they open matches, in size and time, what the server has when the parts before the last are checked again, after the last one is downloaded: a table republished while its parts were downloaded is downloaded again. To read the data as it arrives, see "Reading without a download" above (experimental). `VerifyOnDownload = false` spares the decompression that checks a `.dbc` when its download ends, and then a CRC-32 that does not match shows only at the end of the reading; with a cache, the entry is marked invalid, and the next opening, once that reader is disposed, downloads it again. For a program that always reads every record, turning it off saves that decompression on each download; on, a download that fails the check is downloaded once more within the same call.
- **The cache is optional.** Entries are keyed by path, size and modification time, written atomically, shared safely between threads and processes, and never removed while a reader has them open. `PruneCacheAsync` and `MaxCacheSizeBytes` keep it tidy. The size limit is soft: it is applied after each download, and an entry in use, a part of a table being opened included, is never removed, so while a file downloads, and while a table opens, the cache can hold up to the limit plus that file or the parts of that table; leave that much free on the disk. Each entry has a small `entry.lock` file used to coordinate threads and processes; pruning keeps lock files and the folders that become empty (a lock file must not vanish while another process may be waiting on it), and `ClearCacheAsync` removes entries not in use together with their lock files and empty folders, for when no other process is downloading into the same cache. On Linux and macOS, `DOTNET_SYSTEM_IO_DISABLEFILELOCKING` turns off the file locks of .NET, and `entry.lock` then no longer coordinates processes: do not share a cache between processes with it set. Use a folder for the cache only: `ClearCacheAsync` removes every empty folder below it. Junctions and symbolic links inside it are never entered.
- **Without a cache** (`CacheDirectory` not set), each download goes to a folder of its own, created directly in the system temporary directory and only if nothing has its name: `Path.GetTempPath()/DbSus-<random id>/` (on Windows usually under `%TEMP%`; on Linux and macOS `$TMPDIR` or `/tmp`). That location cannot be changed: **to keep downloaded files in a folder you control, set `CacheDirectory`.** On the `net10.0` build outside Windows the folder is readable by its owner only (0700); the `netstandard2.0` and `net472` builds (the ones an application on .NET 8 or 9, or on .NET Framework, gets) leave the system's default permissions, usually 0755 on Linux, so on a machine shared with other users they can read the downloaded files: set `CacheDirectory` there. Files opened by `OpenReaderAsync` are deleted, with their folder, when the reader is disposed; a file returned by `DownloadAsync` is yours to delete. Folders left behind for more than 24 hours, whose files are not open, are removed later. The folder that 0.1.0-preview.2 and earlier used, `DbSus/downloads` in the temporary directory, is no longer cleaned up: if you used one of those versions without a cache, you can delete the `DbSus` folder of the temporary directory.
- **A canceled download** with a cache leaves no cache entry, only its `.partial` file, from which the next download resumes, whatever its size; a download that fails before its first byte, for example one whose transfer the server refuses, leaves no `.partial` file. Without a cache, nothing of it is left, and the next download starts from the beginning.
- **What `DbSus.Client` checks of what the server sends:** every path it requests or writes, those built from the names of a listing included, passes the same checks as the paths you give it; the size (`SIZE`) and the time (`MDTM`) of a file must be well formed; a download stops at the size the server announced; and every data connection goes to `Host`, since the address in a `PASV` reply is ignored, so a server cannot send the client to another address. The messages that `DbSus.Client` builds from a server reply show its control characters escaped; exceptions raised by FluentFTP, kept as inner exceptions, are not changed.
- **What plain FTP leaves open:** the CRC-32 of a `.dbc` detects corruption, not tampering, and a file that is not a `.dbc` is checked only for its size. Whoever can write to the cache folder can change what is in it, and a junction (tested on Windows) or a link inside it is followed when writing, so the folder should be writable only by you. The size of a listing has no limit.

When a connection fails or takes long, see [FTP troubleshooting](https://github.com/euclydesuchoas/dbsus/blob/main/docs/ftp-troubleshooting.md).

## Exceptions

| Exception | When |
|---|---|
| `ArgumentException` | The path is not acceptable (the message says why); a request to the catalog is malformed: a year where a month is needed, a period that is not set, a dataset the catalog does not have, or a dataset without the files asked for (by state, or for the whole country); or a `DatasusFileRequest` given to `DownloadAsync` has a table or read options. |
| `ArgumentOutOfRangeException` | In the catalog: a value that is not a state, or a period outside the folder layouts the catalog knows for the file type (see "Periods the catalog refuses" below). |
| `FileNotFoundException` | The file does not exist (FTP 550 to a request for a file), a part before the last one is missing, or the server has no table for a dataset and period, of a state or for the whole country (the message says when only a preliminary one exists, and when the folder of preliminary data could not be listed). |
| `DatasusTransferException` | The base of the next three: a transfer with the server failed. Catch it to handle all of them; `Attempts`, `FtpReplyCode` and `RemotePath` are defined here. |
| `DatasusRetriesExhaustedException` | Transient failures persisted after every retry, or a download found the file changed on the server at every attempt. `Attempts`, `FtpReplyCode` (e.g. `421`) and `RemotePath` tell the details; the last failure is the inner exception. From 0.1.0-preview.9 the message also says how long the attempts took and how each one failed ([FTP troubleshooting](https://github.com/euclydesuchoas/dbsus/blob/main/docs/ftp-troubleshooting.md)). |
| `DatasusRequestRefusedException` | The server refused the request with a permanent reply (FTP 5xx, e.g. `530`); not retried. Same properties. For FTP 550, see "FTP 550" below. |
| `DatasusRemoteFileChangedException` | Reading without a download (experimental): a part changed on the server, found by `Read` or by the opening. `Expected` and `Current` give both versions (see "A table that changed" below). A download never throws it: it downloads the new version instead. |
| `InsufficientDiskSpaceException` | Not enough free space for the file (`Directory`, `RequiredBytes`, `AvailableBytes`), checked before the transfer. |
| `IOException` | A file of a cache entry could not be written (for example, on .NET Framework without long path support, a path too long for a deep `CacheDirectory`: see [compatibility](https://github.com/euclydesuchoas/dbsus/blob/main/docs/compatibility.md)). The original exception is the inner exception. |
| `IOException` | Part names on the server are ambiguous, or an invalid cached copy is still open by a reader. `DatasusRetriesExhaustedException`, `DatasusRequestRefusedException` and `DatasusRemoteFileChangedException` (through `DatasusTransferException`), and `InsufficientDiskSpaceException`, also derive from `IOException`, so a `catch (IOException)` still sees them. |
| `InvalidDataException` | A downloaded `.dbc` failed its CRC-32 check twice, a remote header is invalid, or, while reading, the data is corrupt or fails its checksum at the end. |
| `TimeoutException` | Another thread or process held the same cache entry for longer than `LockTimeout` (10 minutes by default). |
| `InvalidOperationException` | Reading without a download (experimental): `MaxConnections` is 1, or `MaxConnections` − 1 readers from `OpenStreamingReaderAsync` and `OpenNationalStreamingReaderAsync` are open already. Nothing was sent to the server. |
| `OperationCanceledException` | The cancellation token was canceled. |
| `ObjectDisposedException` | A method of `DatasusClient` was called after the client was disposed, or the client was disposed while the operation waited for a connection or opened one. Reading without a download (experimental): from `Read`, when a new transfer was needed after the client was disposed, or when the reader was disposed. |
| `NotSupportedException` | From `DatasusDataset`: the path asked for is of files the file type does not have (`GetNationalPath` of one with files by state only, or `GetPath` of one with a file for the whole country only). From the client, on .NET Framework only: the FluentFTP version in use did not report its connections to the client (see [compatibility](https://github.com/euclydesuchoas/dbsus/blob/main/docs/compatibility.md)). |

- **FTP 550.** For a file, 550 is not a `DatasusRequestRefusedException`: it is the missing file (`FileNotFoundException`). For a listing, 550 is one: FTP uses it both for a folder that does not exist and for one that may not be read, so a refused listing is never reported as a missing file, and `FindTableAsync`, `ListTablesAsync`, `FindPartsAsync` and `OpenReaderAsync`, which list a folder first, let it through. The one exception is the folder of preliminary data (SIM, SINASC, ESUSNOTIFICA and SINAN have one), which is optional: a 550 to its listing is taken as there being no such folder.
- **Deciding what to do.** Use the type of the exception and `FtpReplyCode`. The messages are for people and logs: their wording may change in any version. The type of an inner exception, and of `DatasusRetryInfo.Exception`, is not part of the contract either.
- **Periods the catalog refuses.** `ArgumentOutOfRangeException` comes for a period before the oldest folder layout the catalog knows for the file type, or, for a dataset whose file names carry two digits of the year (every monthly one, and the yearly ones of PCE, RESP, ESUSNOTIFICA-DCCR, the five SIM file types for the whole country only and every one of SINAN), for a period more than ninety-nine years after the start of the layout in use now, whose file name would be the one of an earlier period.
- **A table that changed.** Reading without a download finds a changed part before one of its transfers opened or resumed (from `Read`), or at the opening: the first part, or a later part whose header no longer fits the table (from `OpenStreamingReaderAsync` or `OpenNationalStreamingReaderAsync`). To read the new one, open the reader again by path, or with the table found again (`FindTableAsync`): a table found earlier keeps the version it was found with.
