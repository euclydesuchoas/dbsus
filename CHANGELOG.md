# Changelog

All notable changes to this project are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow
[Semantic Versioning](https://semver.org/) (during 0.x, a minor version may break the API).

## [Unreleased]

## [0.1.0-preview.9] - 2026-12-17

### Known limitations

The limitations of 0.1.0-preview.8 still hold.

### Changed

- `DbSus.Client`: reading without a download is marked experimental with `[Experimental("DBSUS001")]`: `OpenStreamingReaderAsync` (its four overloads) and `OpenNationalStreamingReaderAsync`. Code that calls them no longer compiles until it suppresses DBSUS001, with `<NoWarn>$(NoWarn);DBSUS001</NoWarn>` in the project file or `#pragma warning disable DBSUS001` in the code. Their behavior did not change. They stay experimental in 1.0.0, outside its compatibility promise, and become stable in a later 1.x minor version; what that takes, and the compilers that show the mark, are in [experimental features](https://github.com/euclydesuchoas/dbsus/blob/main/docs/experimental.md). `DatasusProgressStage.Streaming` is not marked.
- `DbSus.Client`: when the attempts run out, the message of `DatasusRetriesExhaustedException` also says how long they took, the waits included, and how each one failed, by groups of attempts in a row that failed the same way in the same step. How to read it is in [FTP troubleshooting](https://github.com/euclydesuchoas/dbsus/blob/main/docs/ftp-troubleshooting.md).
- `DbSus.Client`: in that message, an attempt that failed in a transfer is timed from the last data it received.
- `DbSus.Client`: when a data connection cannot be made, the message says whether the client had opened one to the server before, and how long ago, instead of always giving a firewall or NAT as a possible cause.
- `DbSus.Client`: the beginning of that message did not change, nor did `InnerException` and `FtpReplyCode`, which are those of the last failure.
- `DbSus.Client`: the wording of the messages is not part of the contract. To decide what to do, use the type of the exception and `FtpReplyCode`.

### Fixed

- `DbfHeader.Fields` (`DbSus`) and `DatasusTableInfo.Parts` (`DbSus.Client`) are read-only collections now. A cast to `List<T>` or to an array let code change them, and a table changed that way was then read by `OpenReaderAsync(table)` and `OpenStreamingReaderAsync(table)`; that cast now fails, and so does a change through `IList<T>` (`NotSupportedException`). Their declared type, `IReadOnlyList<T>`, did not change.
- `DbSus.Client`: a `DatasusClient` with a cache kept a lock object for every cache entry it had downloaded or read, for as long as it lived, so a client shared by an application for a long time grew with every file. It now keeps one only while a call uses the entry.

### Notes

- `DbSus.Client`: the documentation of `DatasusRetriesExhaustedException`, `DatasusRequestRefusedException` and `DatasusRetryInfo.Exception` now says that the type of the inner exception is not part of the contract and that, to decide what to do, `FtpReplyCode` is the one to use; the message is for people and logs. The summaries of the two exceptions are shorter, with the details in their remarks.

## [0.1.0-preview.8] - 2026-11-30

### Known limitations

The limitations of 0.1.0-preview.7 still hold.

### Fixed

- `DbSus.Client`: disposing a `DatasusClient` while one of its operations was opening a new connection (to start, or to retry or resume a transfer) let that operation go on with the new connection after the client was disposed; a reader from `OpenStreamingReaderAsync` could then resume its transfer. Now that connection is closed unused as soon as it is made, and the operation fails with `ObjectDisposedException`, as one that waits for a connection does.

### Notes

- `DbSus.Client`: the documentation of `DatasusClientOptions.ReadTimeout` now says what it limits: every reply on the control connection (the greeting, the login and the reply to each command, such as `SIZE`, `MDTM`, `REST` and the final reply of a listing; `QUIT` when a connection closes) and each read of data. Lowering it to find a stalled transfer sooner also leaves a slow server less time to answer each command. Its behavior did not change.

## [0.1.0-preview.7] - 2026-11-23

### Known limitations

The limitations of 0.1.0-preview.6 still hold.

### Changed

- `DbSus.Client` no longer cleans up `DbSus/downloads` in the system temporary directory, the shared folder that 0.1.0-preview.2 and earlier used for downloads without a cache; 0.1.0-preview.4 to 0.1.0-preview.6 still removed what those versions left there. If you used 0.1.0-preview.2 or earlier without a cache, you can delete the `DbSus` folder of the temporary directory.

### Notes

- The README, which is also the page of both packages on nuget.org, is shorter: it keeps what the library is, how to install it, two short examples, the main limitations and the security notes, and the details it had are in the guides it links to.
- A package test in CI now also runs on .NET 11: an application that targets `net11.0`, built with SDK 11, gets the `net10.0` build of both packages and runs on the .NET 11 runtime.

## [0.1.0-preview.6] - 2026-11-16

### Added

- `DbSus.Client` reports the progress of one call. `OpenReaderAsync`, `OpenStreamingReaderAsync` and `DownloadAsync` have a new overload that takes a `DatasusFileRequest`: by path or by table, with the read options and an `IProgress<DatasusProgressInfo>` of that call alone, also on a client shared by the whole application. A report has the operation, the file's path, the stage (`Downloading`, `Verifying`, `FromCache`, `Streaming`), the bytes done and the total, and the byte the transfer resumed from. It comes at the start of each transfer and of each check, when a file reaches its size, and in between at most once every 250 ms; the callback's exceptions are ignored. Reading without a download, the bytes counted are the ones received, not the ones the reader has consumed. With a cache, a call that waits for the entry another call is downloading receives one `FromCache` at the end. `DownloadAsync` refuses a request with a table or with read options, with `ArgumentException`. The other overloads do not change, but a call of `DownloadAsync` with a literal `null`, which could only throw, no longer compiles: it is ambiguous between the two. See "Following the progress of one call" in the client guide.
- A place for questions and comments: the Discussions of the repository, at https://github.com/euclydesuchoas/dbsus/discussions, and an issue form for comments on use, beside the one for bugs. Both forms ask for the package version, the target framework or runtime and the operating system. The README and the release notes of the packages point to them.

### Known limitations

The limitations of 0.1.0-preview.5 still hold, except that resuming with `REST` is no longer exercised against simulated servers only (see Notes). These are the ones of reading without a download, and one more:

- After the token of a reader from `OpenStreamingReaderAsync` or `OpenNationalStreamingReaderAsync` is canceled, the reader keeps its place among the connections, and among the readers the client allows, until it is disposed if the transfer of the part being read already had every byte when it saw the cancellation. Disposing the reader always lets both go: dispose it after a cancellation too.
- Reading without a download moves its transfers forward on threads of the thread pool. With a fixed cap on the pool's threads, an opening blocked on from a thread of the pool, or reads made from threads of the pool, can stay stopped, without an exception, until threads of the pool are free. With the pool at its defaults that can only delay them, but the delay can reach seconds: in a test against a local server that shares the same pool, the slowest opening on .NET Framework 4.8.1, limited to two cores with other work on them, took up to about 10 s; on .NET 10, in the same conditions, less than 0.4 s. Await the opening and read from a thread outside the pool: the client guide has an example.
- Each part already read keeps its buffer until the reader is disposed, so a table of many parts holds more memory toward its end.
- A transfer that ends without the server's final reply makes the next command on that connection wait first, for a while that the FTP library sets, and then go on; the data read is not affected. This holds for downloads as well.
- On Linux and macOS, `DOTNET_SYSTEM_IO_DISABLEFILELOCKING` turns off the file locks of .NET, and the `entry.lock` of each cache entry then no longer coordinates processes: do not share a cache between processes with it set.

### Changed

- Disposing a `DatasusClient` now makes an operation that waits for one of its connections fail at once with `ObjectDisposedException`, without connecting. Before, it went on waiting until a connection was given back, and then opened a new one, after the client was disposed. An operation under way on a connection still goes on to its end. The exception names the client (`ObjectName` is `DbSus.Client.DatasusClient`), as it does when a method of a disposed client is called; before, an operation that needed a connection after `Dispose`, to retry, got one that named an internal type.
- `DatasusClientOptions.RootPath` is now checked when the client is created, with the rules of every path, and a root that is not acceptable makes the `DatasusClient` constructor throw `ArgumentException`, whose message says why. Before, only its leading `/` was checked, and a root with a line break in it could add commands to those sent to the server.
- A path with a control character, an invisible format or line separator character (U+200B, U+202E, U+2028 and the like), `%` or `;` is now rejected with `ArgumentException` before anything is sent, and the message shows such characters as `\uXXXX`. Before, the FTP library refused `%`, `;` and some of those characters when it opened a transfer, and that refusal was retried as a transient failure until the retries ran out. A refusal of a path by the FTP library is now an `ArgumentException` too, never retried, and no command sent to the server holds a line break or a NUL.

### Fixed

- `DbSus.Client`: after a connection was closed by force (on a cancellation, a read timeout, or the limit of a resumed opening that ran out), the FTP library could open it again by itself within the call under way, log in and send the call's commands on a connection that neither the cancellation nor the limit could close any more, so the call lasted as long as the library's own timeouts allowed. A connection closed by force now opens no other: the call fails as a transient failure, and a retry uses a new connection.
- With a cache and `MaxCacheSizeBytes`, `OpenReaderAsync` could remove a part of the table it was opening, already downloaded, to make room for the next part, and then fail with a `FileNotFoundException` about that local file: when the table held more than the limit, or when other entries used more recently filled it. Each part is now opened as soon as it is downloaded, and an entry in use is never removed, so the limit is soft: while a table opens, the cache can hold up to the limit plus its parts, as it can hold up to the limit plus a file while that file downloads.
- With a cache, a download that failed before its first byte, for example one whose transfer the server refused, left an empty `.partial` file in its cache entry until the clean-up of orphans a day later. It is no longer left; a `.partial` file with bytes in it still stays, for the next download to resume.

### Notes

- Resuming a dropped transfer with `REST` was exercised once against the real DATASUS server, in November 2026, on one file, with the drop made on the client's side, in a download and in the reader without a download. A table of several parts, a drop started by the server, and the fallback to byte 0 when a resumption does not open were not exercised.
- The client guide and the XML of `VerifyOnDownload` now say when it can be turned off: for a program that always reads every record, that saves one decompression on each download, at the cost of finding a corrupt download only at the end of the reading.

## [0.1.0-preview.5] - 2026-10-27

### Added

- `DbSus.Client` reads a table straight from the server, without a download, with `OpenStreamingReaderAsync`, an opt-in feature in preview: its API and its behavior may change before a stable release. It was validated against simulated servers, and against the real server on reads without a drop; a resumption against the real server has not been exercised yet. Feedback is welcome. It takes a path, of any part or of the unsplit name, whose folder it lists to find the other parts, or a `DatasusTableInfo`, whose parts it reads as they are, and returns a `DbfReader` over every part of the table, in order. Nothing is written to disk: the cache and the temporary folder are not used, and `VerifyOnDownload` does not apply.
- Each reader from `OpenStreamingReaderAsync` holds one place among the client's connections for its whole life (the connection in it changes along the way; after a checksum failure, the place is held until the reader is disposed; after a cancellation of the token, so are the place and its place among the readers, if the transfer of the part being read already had every byte when it saw the cancellation), and at most `MaxConnections` − 1 readers are open at a time; one more, or any with `MaxConnections` = 1, fails at once with `InvalidOperationException`. A reader that is disposed, or has read its last part, no longer counts among them at once; a transfer of it still under way is closed without waiting for the server, and its place among the connections is free once that is done. `Read` blocks while it waits for the server, the cancellation token holds for the life of the reader, and each part's CRC-32 is checked at the end of that part, so the records are confirmed only when `Read` returns `false`. A transfer that drops or stalls resumes on a new connection with the usual retries and `OnRetry`, counted in a row; a part found changed on the server before one of its transfers opens or resumes makes `Read` throw the new `DatasusRemoteFileChangedException`, with both versions. A buffer of about 1 MiB is held for each part read, until the reader is disposed. See "Reading without a download" in the client guide.
- `OpenStreamingReaderAsync(dataset, uf, period)` and `OpenNationalStreamingReaderAsync(dataset, period)`, in preview as well, find the table in the folder of final data as `OpenReaderAsync(dataset, uf, period)` and `OpenNationalReaderAsync` do, with the same exceptions, and read it without a download. Their arguments are checked, and the place among the streaming readers taken, before anything is sent to the server.

### Known limitations

- Reading without a download moves its transfers forward on threads of the thread pool. With a fixed cap on the pool's threads, an opening blocked on from a thread of the pool, or reads made from threads of the pool, can stay stopped, without an exception, until threads of the pool are free. Await the opening and read from a thread outside the pool.
- Each part already read keeps its buffer until the reader is disposed, so a table of many parts holds more memory toward its end.
- Resuming a dropped transfer with `REST` was exercised against simulated servers only, never against the real server.
- A transfer that ends without the server's final reply makes the next command on that connection wait first, for a while that the FTP library sets, and then go on; the data read is not affected. This holds for downloads as well (see the FTP troubleshooting guide).
- After the token of a reader from `OpenStreamingReaderAsync` or `OpenNationalStreamingReaderAsync` is canceled, the reader keeps its place among the connections, and among the readers the client allows, until it is disposed if the transfer of the part being read already had every byte when it saw the cancellation. Disposing the reader always lets both go: dispose it after a cancellation too.

### Changed

- `DbSus.Client` gives the opening of a transfer that resumes an interrupted download, from a byte beyond the start, a limit of its own: 5 seconds from the passive-mode request to the server's reply to the transfer command. Past it the connection is closed and the attempt counts as a transient failure, retried on a new connection with the usual backoff and `OnRetry`. Before, such an opening could wait as long as `ReadTimeout`, or until the operating system gave up on an unanswered command. Opening a transfer from the start keeps `ReadTimeout` alone.
- An interrupted download still resumes from where it stopped, and so does a partial download left by an earlier call or another process sharing the cache. When an attempt fails to open such a resumption, the next attempt of the same call starts over from the beginning of the file, without resuming, if at most 16 MiB had been received or if it is the last attempt that `MaxRetries` allows; otherwise it tries to resume again. That attempt first checks the file's size and time again, as every attempt that goes on with a partial download does. A failure in the middle of a transfer that opened never makes the download start over. With `MaxRetries` set to 0, a resumption that fails to open is thrown as any other failure, and the partial download is kept.

### Fixed

- `ReadHeaderAsync` threw `InvalidDataException`, without retrying, when the transfer ended inside the header of a file the server announces as longer. That is a transfer cut short: it is now retried, as any transient failure. A file that really ends inside its header still throws `InvalidDataException`, and is not retried.
- `DbSus.Client` could leave a connection open after `Dispose`, when an operation gave it back to the client while the client was being disposed. It is now closed.
- In `DbSus`, after `DbfReader.Read` threw at the end of a part (a checksum that does not match, or a stream that fails while the end of the part is read), the next call returned `false`, or moved on to the next part, as if the part's records had been confirmed. Every later call now throws the same exception again.
- After `DownloadAsync` or `OpenReaderAsync` started over three times because the file changed on the server, a fourth change escaped as an exception of an internal type, which derives neither from `IOException` nor from `DatasusTransferException`. It is now a `DatasusRetriesExhaustedException`, whose message says that the file changed on the server at every attempt.
- In `DbSus`, after the stream of a part failed while `DbfReader.Read` read a record (a transfer that fails, a stream that was closed), the reader kept that half-read record as current, and the next call went on from where the stream had left off: when the stream worked again, it could return a record made of the end of one and the start of the next. There is now no current record after such a failure, and every later call throws the same exception again. A field whose content does not convert is no such failure.
- Without a cache, when `OpenReaderAsync` failed to download a part of a table after downloading the parts before it (the server refused it, its retries ran out, or the call was cancelled), those parts stayed in folders of their own under the system temporary directory until the clean-up of folders older than 24 hours. They are now deleted, with their folders, before the same exception comes out.
- In `DbSus`, after a read of the stream from `DbcFile.OpenAsDbf` threw for a checksum that does not match, the next read returned 0, a clean end of the file. Every later read now throws the same exception again, as `DbfReader.Read` does.
- `OpenReaderAsync` could return a table whose parts came from two versions, when the table was republished on the server part by part while its parts were downloaded: a part downloaded before the republication, with a later part downloaded after it. Once the last part is downloaded, the parts before it are now asked for their size and time again; if one changed, the table is downloaded again with the versions the server has then, a part that did not change coming from the cache when there is one. After three such restarts it throws `DatasusRetriesExhaustedException`, whose message says that a part changed on the server at every attempt. This costs one more request of the size and time for each part before the last. When only a later part changes, and the parts before it do not, the table read is still the one the server has.

## [0.1.0-preview.4] - 2026-10-21

### Fixed

- `DbSus.Client` declares the upper bound of its `DbSus` dependency as `0.2.0-a` instead of `0.2.0-0`, which nuget.org refuses because the label has only digits. For this version the range is `[0.1.0-preview.4, 0.2.0-a)`; it still leaves out `0.2.0` and its previews.

### Notes

- `DbSus` 0.1.0-preview.4 has the same code as 0.1.0-preview.3; it is published so that both packages carry the same version.

## [0.1.0-preview.3] - 2026-10-21

`DbSus` 0.1.0-preview.3 was published. `DbSus.Client` 0.1.0-preview.3 was not: nuget.org rejected its dependency range (see 0.1.0-preview.4), so its changes are in 0.1.0-preview.4.

### Added

- The `net10.0` build of `DbSus` is marked as compatible with trimming and Native AOT; `DbSus.Client` and the other builds of `DbSus` (`netstandard2.0`, `net472`) are not marked. How it was verified: a CI job publishes an application that uses it trimmed (self-contained, for Linux x64 and Windows x64) and with Native AOT (Windows x64), where any warning of the trimmer or of the Native AOT compiler fails the job; it runs each published application on data the program builds itself and produces the same output as a normal build. Native AOT was not tested on other platforms, nor trimming on other architectures, and `DataTable.Load` is not compatible with trimming because of `System.Data`.

### Changed

- `DbSus.Client` declares `DbSus` from its own version up to the next minor version, which it excludes together with its previews (for this version, `[0.1.0-preview.3, 0.2.0-0)`), instead of that version or any later one; NuGet warns (NU1608) when it is combined with a later `DbSus`.
- `DbSus.Client` opens each data connection with `PASV`, ignores the address in the reply and connects to `Host` (FluentFTP's `PASVEX` mode); it used to send `EPSV` when the server listed it and otherwise follow the address the server named. Over IPv6, FluentFTP sends `EPSV` in its place. The client no longer depends on FluentFTP's `AutoPassive` fallback, which FluentFTP 55.1.0 changed. A server that sends its data from an address other than `Host` is no longer supported.
- Without a cache, `DbSus.Client` puts each download in a folder of its own, `DbSus-<random id>`, directly in the system temporary directory, and removes it when the reader is disposed; earlier versions used a shared `DbSus/downloads`. On the `net10.0` build outside Windows the folder is readable by its owner only; the `netstandard2.0` build (the one applications on .NET 8 and 9 get) and the `net472` build keep the system's default permissions (usually 0755 on Linux). Folders left behind are cleaned up after 24 hours, without delaying a download.

### Fixed

- The messages that `DbSus.Client` builds from a server reply show its control, format and line separator characters escaped (`\xNN`, `\uXXXX`) and keep at most 512 characters of it; exceptions raised by FluentFTP, kept as inner exceptions, are not changed.
- A size that the disk cannot hold, announced by the server, fails with `InsufficientDiskSpaceException` before the folder of the cache entry is created, so no empty folder is left behind.

## [0.1.0-preview.2] - 2026-10-16

### Changed

- When reading a `.dbc`, a full decompression takes about 64% to 67% less time than in 0.1.0-preview.1 on .NET 10, about 65% less on .NET 8 and about 53% to 55% less on .NET Framework 4.8.1 (measured): the CRC-32 is computed eight bytes at a time, Huffman codes are decoded through lookup tables, and copies are written as blocks straight into the caller's buffer. The output and the checks are the same, and the API has not changed.
- With `DbcReadOptions.VerifyChecksum` set to `false`, the CRC-32 is no longer computed, which takes about 29% to 31% less time for a full decompression on .NET 10 and .NET 8, and about 22% to 25% less on .NET Framework 4.8.1 (measured); a file whose data does not match its CRC-32 is read without an error, as before. Nothing changes with the default (`true`).
- The release notes of the packages point to this changelog.

## [0.1.0-preview.1] - 2026-10-14

### Added

#### DbSus

- DBC decompression to DBF (`DbcFile.OpenAsDbf`, `DbcFile.ConvertToDbf`), with the CRC-32 check (`DbcReadOptions`).
- `DbcReadOptions.ChecksumMismatch`, a callback to react specifically to a checksum failure; it is called with a `DbcChecksumMismatch` (part index and name, stored and computed CRC-32) just before the exception.
- `DbfReader`, a streaming `DbDataReader`: typed getters, raw bytes (`GetRawBytes`), field projection (`DbfReadOptions.Columns`), deleted records (`IncludeDeletedRecords`), blank strings as null (`BlankStringsAsNull`), and the encoding taken from the header's language driver ID, with a fallback (`FallbackEncoding`).
- `DbfReader.EncodingSource` tells where the encoding came from: `DbfReadOptions.Encoding`, the header's language driver ID, or the fallback.
- `DbfReadOptions.UnconvertibleValues` (`DbfUnconvertibleValueHandling`): what the reader does with the content of an `N`, `F` or `D` field that is not a number or a date. `Throw`, the default, is a `FormatException`, whose message points at the option and never has the content; `AsterisksAsNull` reads as null a field filled with asterisks; `Null` reads as null whatever does not convert. It does not apply to `L` fields nor to converted `C` fields.
- Conversions of character fields (`DbfFieldConversion`): `Int32`, `Int64`, `Decimal`, and `Date` with the formats `yyyyMMdd`, `ddMMyyyy` and `yyyyMM`.
- Tables split into parts, read as one table (`DbSusFile.FindParts`, `OpenReader`, `OpenDbcReader`, `DbcPart`).

#### DbSus.Client

- `DatasusClient` for the DATASUS FTP server: listing, file size and date, discovery of the parts of a split table, header reading without a full download, resumable downloads checked with the DBC's CRC-32, an optional cache, and a reader over remote files (`OpenReaderAsync`).
- Retries of transient failures with exponential backoff (`MaxRetries`, `InitialRetryDelay`, `OnRetry`), and typed exceptions (`DatasusTransferException`, `DatasusRetriesExhaustedException`, `DatasusRequestRefusedException`, `InsufficientDiskSpaceException`).
- Read timeouts and cancellation (verified on .NET 10 and .NET Framework 4.8.1).
- On .NET Framework, a `NotSupportedException` when the FluentFTP version in use does not report its connections to the client.
- A catalog of 112 DATASUS file types, from SIASUS, SIHSUS, CNES, SIM, SINASC, CIHA, CIH, SISPRENATAL, SISCOLO, SISMAMA, PCE, RESP, ESUSNOTIFICA, PO and SINAN (`DatasusCatalog`, `DatasusDataset`, `DatasusUf`, `DatasusPeriod`), to build paths (`GetPath`, `GetCandidatePaths`) and to find, list and open tables by dataset, state and period (`FindTableAsync`, `ListTablesAsync`, `OpenReaderAsync`).
- The file for the whole country, which SIM-DO, SINASC-DN, PCE and RESP have beside the files of the states and 69 file types have alone, the 58 of SINAN among them (`GetNationalPath`, `GetNationalCandidatePaths`, `FindNationalTableAsync`, `ListNationalTablesAsync`, `OpenNationalReaderAsync`); `DatasusDataset.Coverage` says which files a file type has.
- The folder layout that came before the one in use now, for nine file types: SIASUS-PA, SIHSUS RD, SP and RJ, SIM DO, DOEXT, DOFET and DOINF, and SINASC-DN.
- The numbered parts of SIASUS-BI (`BIMG2312_1.dbc`, `BIMG2312_2.dbc`), read through the catalog as one table.
- Paths up to ninety-nine years after the start of the folder layout in use now, for file names with two digits of the year; a later period fails with `ArgumentOutOfRangeException`.

### Notes

- Target frameworks: `net10.0`, `net472` and `netstandard2.0`.
- `DbSus.Client` requires FluentFTP 55.0.0 or later and is tested with FluentFTP 55.0.0; on .NET Framework, other versions may need a binding redirect; SDK-style executables generate it automatically.

### Known limitations

- The handling of stalled reads was verified on .NET 10 and .NET Framework 4.8.1; .NET 8 and 9, Mono, Unity and Xamarin were not checked.
- On .NET Framework and .NET 8, `GetFieldValue<T>` with a nullable type (e.g. `GetFieldValue<int?>`) allocates on every call: about 24 bytes on .NET Framework 4.8.1, and 24 bytes (32 for `decimal?`) on .NET 8. The non-nullable forms do not, nor do the nullable forms on .NET 9 and .NET 10 (measured).
- On .NET Framework without long path support, a deep `CacheDirectory` can make a cache entry's path longer than 260 characters; the download then fails with an `IOException` before the file's data is requested. Keep `CacheDirectory` short (see the compatibility guide). The failure was not observed on .NET 10.
- A listing can be partial if the client's read of it fails while the server still answers `226`. `FindPartsAsync` reduces the risk for split tables but does not remove it; `ListAsync` and `ListTablesAsync` return the listing as received, so a partial one omits files without any error. `FindTableAsync` asks the server for the file itself.
- The catalog covers 112 file types: 43 by state, four of which also have a file for the whole country, and 69 with a file for the whole country only; it knows the folder layout that DATASUS uses now and, for nine of them, the one before it. It checks the shape of a request, never whether the file exists, and the files outside it are reached with paths as strings (see the DATASUS paths guide).
- One real file with records of 111 of the 112 file types was read with DbSus, usually a small and old one, and one of each of the nine older layouts. Not read: any file of SINAN-INFL, because no file of it was found on the server (the catalog has it, with the folders and the file name of the other SINAN file types, because the file transfer page of the DATASUS website lists it); the records of the files for the whole country of SIM-DO and SINASC-DN, of which only headers were read (those of PCE and RESP were read); and a complete set of numbered parts of SIASUS-BI. Layouts can differ in other periods.
- In twelve SINAN files read, some numeric and date fields did not convert (see `DbfReadOptions.UnconvertibleValues`).
