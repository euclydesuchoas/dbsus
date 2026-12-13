namespace DbSus.Client;

// What the [Experimental] attribute of reading without a download says. Callers suppress the diagnostic by its ID, and every version that carries the mark has the URL in
// its binary: the ID is never reused for another feature, and docs/experimental.md never changes its name.
internal static class Experiments
{
    internal const string StreamingDiagnosticId = "DBSUS001";

    internal const string StreamingUrl = "https://github.com/euclydesuchoas/dbsus/blob/main/docs/experimental.md";

    internal const string StreamingMessage = "Reading without a download is experimental: its API and behavior may change in a minor version. To use it, suppress DBSUS001; to tell how it went, use the form at https://github.com/euclydesuchoas/dbsus/issues/new/choose";
}
