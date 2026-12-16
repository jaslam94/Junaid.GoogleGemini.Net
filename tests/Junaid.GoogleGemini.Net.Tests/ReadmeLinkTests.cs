using System.Text.RegularExpressions;
using Xunit;

namespace Junaid.GoogleGemini.Net.Tests;

public class ReadmeLinkTests
{
    private static readonly Regex LinkRegex = new(
        @"!?\[[^\]]*\]\(\s*<?(?<target>[^)\s>]+)>?(?:\s+""[^""]*"")?\s*\)");

    private static readonly Regex HtmlRegex = new(
        @"(?i)\b(?:href|src)\s*=\s*[""'](?<target>[^""']+)[""']");

    private static readonly Regex ReferenceRegex = new(
        @"^\s*\[(?!\^)[^\]]+\]:\s*<?(?<target>\S+?)>?(?:\s+[""'][^""']*[""'])?\s*$");

    [Fact]
    public void Readme_HasNoRelativeLinkTargets()
    {
        var path = Path.Combine(RepositoryRoot(), "README.md");
        var lines = File.ReadAllLines(path);
        var failures = new List<string>();

        for (var index = 0; index < lines.Length; index++)
        {
            var lineNumber = index + 1;
            var line = lines[index];

            foreach (Match match in LinkRegex.Matches(line))
            {
                CheckTarget(match.Groups["target"].Value, lineNumber, failures);
            }

            foreach (Match match in HtmlRegex.Matches(line))
            {
                CheckTarget(match.Groups["target"].Value, lineNumber, failures);
            }

            var reference = ReferenceRegex.Match(line);
            if (reference.Success)
            {
                CheckTarget(reference.Groups["target"].Value, lineNumber, failures);
            }
        }

        Assert.True(
            failures.Count == 0,
            "NuGet renders relative links as empty links. Use an absolute URL." +
            Environment.NewLine +
            string.Join(Environment.NewLine, failures));
    }

    private static void CheckTarget(string target, int lineNumber, List<string> failures)
    {
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("#", StringComparison.Ordinal))
        {
            return;
        }

        failures.Add($"README.md:{lineNumber}: {target}");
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
