# Experimental features

What the diagnostic DBSUS001 means, how to use the feature it marks, and when that feature becomes stable. Every version of `DbSus.Client` that carries the mark points to this page, so it keeps its name.

## DBSUS001: reading without a download

`DbSus.Client` reads a table straight from the server, without a download, with five methods marked experimental:

- `OpenStreamingReaderAsync(path)`, `OpenStreamingReaderAsync(request)`, `OpenStreamingReaderAsync(table)` and `OpenStreamingReaderAsync(dataset, uf, period)`;
- `OpenNationalStreamingReaderAsync(dataset, period)`.

A call to any of them does not compile until the diagnostic DBSUS001 is suppressed. The other methods of the client are not marked, nor is `DatasusProgressStage.Streaming`, the stage that only these readers report.

How the feature works, and its limits, are in [Reading without a download](https://github.com/euclydesuchoas/dbsus/blob/main/docs/client.md), a section of the client guide, and in [FTP troubleshooting](https://github.com/euclydesuchoas/dbsus/blob/main/docs/ftp-troubleshooting.md).

## What the mark changes

It changes no behavior: the methods work as they did before they were marked. It changes the promise:

- From 1.0.0 on, the rest of the API follows [Semantic Versioning](https://semver.org/): a breaking change only in a major version.
- The marked methods stay outside that promise in 1.0.0: a minor version (1.x) may still change their API or their behavior, and the changelog says so when one does.
- When the criteria below are met, a minor version 1.x removes the mark, and from then on these methods follow the promise like the rest. Removing it breaks nothing: code that suppressed DBSUS001 keeps compiling.

## How to suppress it

For the whole project, in the project file:

```xml
<PropertyGroup>
  <NoWarn>$(NoWarn);DBSUS001</NoWarn>
</PropertyGroup>
```

Or only around the calls, in the code:

```csharp
using DbSus.Client;

await using var client = new DatasusClient(new DatasusClientOptions { MaxConnections = 2 });

#pragma warning disable DBSUS001 // Reading without a download is experimental.
using var reader = await client.OpenStreamingReaderAsync(DatasusCatalog.SiaSus.PA, DatasusUf.MG, DatasusPeriod.OfMonth(2024, 7));
#pragma warning restore DBSUS001
```

## Which compilers show it

- **The .NET 10 SDK and later** report DBSUS001 as an error, with a short message and the link to this page.
- **The .NET 8 SDK** (and Visual Studio 2022 17.8 and later with it) reports the same error with the link only, without the message.
- **Older compilers ignore the mark:** the code compiles without the diagnostic, and nothing in the build says that the feature is experimental.

The mark is the same in every build of the package (`net10.0`, `net472` and `netstandard2.0`), so it shows in .NET and .NET Framework projects alike, whatever the C# version of the project.

## When it becomes stable

A minor version 1.x removes the mark when all of these hold:

- **The known limits of the reader are fixed or explicitly accepted:** after a cancellation of its token, or after a checksum failure, a reader keeps its place among the connections until it is disposed; and opening a reader when no place is free fails at once instead of waiting for one.
- **The thread pool:** with a fixed cap on the threads of the thread pool, blocking on the opening, or reading from threads of the pool, can stall the reader. Either the library handles it, or the recommendation (await the opening, and read from a thread outside the pool) is confirmed in practice.
- **More checks against the real DATASUS server:** a table in several parts, a transfer dropped by the server, and a connection that the server closes while the consumer pauses.
- **Use outside this project without a serious defect:** reports from people who suppressed DBSUS001, or some weeks without a problem reported.
- **The tests of the feature in CI** run without timing tests that fail now and then.

## Tell how it went

If you use reading without a download, tell how it went, good or bad, with the form "Comment on your use" on the [new issue page](https://github.com/euclydesuchoas/dbsus/issues/new/choose). For a problem, use the bug report on the same page. Do not attach DATASUS files or paste records: they can hold personal data, and an issue is public.
