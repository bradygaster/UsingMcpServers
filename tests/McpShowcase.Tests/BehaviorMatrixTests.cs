using System.Text.RegularExpressions;
using Xunit;

namespace McpShowcase.Tests;

/// <summary>
/// Keeps <c>docs/behavior-matrix.md</c> complete: one row per behavior record, no blank cells,
/// and every local link pointing at a file or directory that exists.
/// </summary>
public sealed partial class BehaviorMatrixTests
{
    private static readonly string RepoRoot = FindRepoRoot();
    private static readonly string MatrixPath = Path.Combine(RepoRoot, "docs", "behavior-matrix.md");

    [Fact]
    public void EveryBehaviorRecord_HasAMatrixRow()
    {
        var rows = string.Join('\n', MatrixRows());
        var records = Directory.GetFiles(Path.Combine(RepoRoot, "docs", "copilot-behavior"), "*.md")
            .Select(Path.GetFileName)
            .Where(name => !name!.StartsWith('_'));

        Assert.All(records, name => Assert.Contains($"(copilot-behavior/{name})", rows));
    }

    [Fact]
    public void MatrixRows_HaveNoBlankCells()
    {
        var rows = MatrixRows().ToList();
        Assert.NotEmpty(rows);
        Assert.All(rows, row =>
        {
            var cells = row.Trim().Trim('|').Split('|');
            Assert.Equal(8, cells.Length);
            Assert.All(cells, cell => Assert.False(string.IsNullOrWhiteSpace(cell), $"Blank cell in: {row}"));
        });
    }

    [Fact]
    public void LocalLinks_Resolve()
    {
        var docsDir = Path.GetDirectoryName(MatrixPath)!;
        var targets = LinkPattern().Matches(File.ReadAllText(MatrixPath))
            .Select(m => m.Groups["path"].Value)
            .Where(p => !p.Contains("://") && p.Length > 0)
            .Distinct()
            .ToList();

        Assert.NotEmpty(targets);
        Assert.All(targets, target =>
        {
            var full = Path.GetFullPath(Path.Combine(docsDir, target));
            Assert.True(File.Exists(full) || Directory.Exists(full), $"Broken link: {target}");
        });
    }

    // Data rows of the "## Matrix" table: start with "|", skipping the header and separator.
    private static IEnumerable<string> MatrixRows() =>
        File.ReadLines(MatrixPath)
            .SkipWhile(l => l != "## Matrix")
            .Skip(1)
            .SkipWhile(l => !l.StartsWith('|'))
            .TakeWhile(l => l.StartsWith('|'))
            .Skip(2);

    [GeneratedRegex(@"\]\((?<path>[^)#\s]*)(#[^)]*)?\)")]
    private static partial Regex LinkPattern();

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, ".mcp.json")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Could not locate the repository root (.mcp.json).");
    }
}
