using System.Text.RegularExpressions;
using DbSus.Tests.TestSupport;
using Xunit;

namespace DbSus.Client.Tests;

// The libraries carry links to files of this repository on main, and every published version keeps
// them in its binary (the URL of the [Experimental] attribute among them): a file they name is never
// renamed or removed. The files are looked for in the checkout the tests run from.
public class RepositoryLinkTests
{
    private const string Prefix = "https://github.com/euclydesuchoas/dbsus/blob/main/";

    private static readonly Regex Link = new(Regex.Escape(Prefix) + "[A-Za-z0-9_./-]+", RegexOptions.CultureInvariant);

    [Fact]
    public void TheUrlOfTheExperimentalAttribute_NamesAFileOfTheRepositoryThatExplainsTheDiagnostic()
    {
        var file = RepositoryFile(Experiments.StreamingUrl);

        Assert.Equal("docs/experimental.md", file);
        var path = Path.Combine(RepositoryPaths.Root, "docs", "experimental.md");
        Assert.True(File.Exists(path), $"{file} is missing: every version of DbSus.Client that carries the mark points to it, so it keeps its name.");
        Assert.Contains(Experiments.StreamingDiagnosticId, File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryLinkToTheRepositoryInTheLibraries_NamesAFileThatExists()
    {
        var source = Path.Combine(RepositoryPaths.Root, "src");
        var links = new List<(string Source, string Url)>();
        foreach (var path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = path.Substring(RepositoryPaths.Root.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var isSource = path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".csproj", StringComparison.Ordinal);
            if (!isSource || segments.Contains("obj") || segments.Contains("bin"))
            {
                continue;
            }

            foreach (Match match in Link.Matches(File.ReadAllText(path)))
            {
                // A link that ends a sentence leaves the period out.
                links.Add((relative, match.Value.TrimEnd('.')));
            }
        }

        Assert.Contains(links, link => link.Url == Experiments.StreamingUrl);
        Assert.All(links, link =>
        {
            var file = RepositoryFile(link.Url);
            Assert.True(File.Exists(Path.Combine(RepositoryPaths.Root, file.Replace('/', Path.DirectorySeparatorChar))), $"{link.Source}: {link.Url} names a file that does not exist.");
        });
    }

    private static string RepositoryFile(string url)
    {
        Assert.StartsWith(Prefix, url, StringComparison.Ordinal);
        var file = url.Substring(Prefix.Length);
        Assert.DoesNotContain("#", file, StringComparison.Ordinal);
        Assert.DoesNotContain("?", file, StringComparison.Ordinal);
        return file;
    }
}
