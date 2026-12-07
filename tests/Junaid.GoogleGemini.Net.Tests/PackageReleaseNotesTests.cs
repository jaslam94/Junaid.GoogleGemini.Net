using System.Xml.Linq;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests;

/// <summary>
/// nuget.org rejects a package whose release notes are longer than 35,000 characters. It does so only
/// at push time, after the tag exists. The first <c>v6.10.0</c> publish failed that way. This test
/// moves the failure to the pull request.
/// </summary>
public class PackageReleaseNotesTests
{
    private const int NuGetLimit = 35_000;

    [Theory]
    [InlineData("Junaid.GoogleGemini.Net")]
    [InlineData("Junaid.GoogleGemini.Net.Extensions.AI")]
    [InlineData("Junaid.GoogleGemini.Net.Testing")]
    public void ReleaseNotes_FitTheNuGetLimit(string project)
    {
        var path = Path.Combine(RepositoryRoot(), project, project + ".csproj");

        var notes = XDocument.Load(path).Descendants("PackageReleaseNotes").SingleOrDefault()?.Value ?? "";

        Assert.True(
            notes.Length <= NuGetLimit,
            $"{project}: the release notes are {notes.Length} characters. nuget.org accepts {NuGetLimit}. " +
            "Remove the oldest entries. ROADMAP.md keeps the history.");
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Junaid.GoogleGemini.Net.sln")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The solution file was not found above the test folder.");
    }
}
