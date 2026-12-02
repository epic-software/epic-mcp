using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Reads the patch of one file once: where each hunk lies on the new side of the diff, and how many lines the
/// patch inserts, removes and replaces.
/// </summary>
/// <remarks>
/// A removal and an insertion count as a replacement when no unchanged line lies between them. The marker for a
/// missing final newline belongs to the line before it and separates nothing. Instances are immutable.
/// </remarks>
internal sealed partial class UnifiedDiff
{
    private readonly IReadOnlyList<Hunk> _hunks;

    private UnifiedDiff(IReadOnlyList<Hunk> hunks)
    {
        _hunks = hunks;
        InsertedLines = hunks.Sum(hunk => hunk.Inserted);
        RemovedLines = hunks.Sum(hunk => hunk.Removed);
        ReplacedLines = hunks.Sum(hunk => hunk.Replaced);
    }

    /// <summary>
    /// Gets the number of lines the patch adds, replacements included.
    /// </summary>
    internal int InsertedLines { get; }

    /// <summary>
    /// Gets the number of lines the patch takes away, replacements included.
    /// </summary>
    internal int RemovedLines { get; }

    /// <summary>
    /// Gets the number of removed lines that an insertion in the same run of changes replaces.
    /// </summary>
    internal int ReplacedLines { get; }

    /// <summary>
    /// Reads a patch, or refuses it when a hunk header cannot be read.
    /// </summary>
    /// <remarks>
    /// A patch with an unreadable header has unknown line numbers, so nothing is concluded from it.
    /// </remarks>
    internal static bool TryParse(string patch, [NotNullWhen(true)] out UnifiedDiff? diff)
    {
        diff = null;
        var hunks = new List<Hunk>();
        Hunk? current = null;
        using var lines = new StringReader(patch);

        while (lines.ReadLine() is { } line)
        {
            if (!line.StartsWith("@@", StringComparison.Ordinal))
            {
                current?.Add(line);
                continue;
            }

            Match header = HunkHeaderRegex().Match(line);
            if (!header.Success
                || !int.TryParse(header.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int newStart))
            {
                return false;
            }

            current?.CloseRun();
            current = new Hunk(newStart);
            hunks.Add(current);
        }

        current?.CloseRun();
        diff = new UnifiedDiff(hunks);
        return true;
    }

    /// <summary>
    /// Tells whether both ends of a line range lie on the new side of one hunk, which is what GitHub accepts as
    /// the anchor of a file comment.
    /// </summary>
    internal bool HasNewSideRange(int startLine, int endLine) =>
        _hunks.Any(hunk => hunk.Contains(startLine) && hunk.Contains(endLine));

    [GeneratedRegex("""^@@ -[0-9]+(?:,[0-9]+)? \+([0-9]+)(?:,[0-9]+)? @@""", RegexOptions.CultureInvariant)]
    private static partial Regex HunkHeaderRegex();

    /// <summary>
    /// One hunk while it is read. A run is a stretch of removed and inserted lines without an unchanged line.
    /// </summary>
    private sealed class Hunk
    {
        private readonly int _newStart;
        private int _runInserted;
        private int _runRemoved;

        internal Hunk(int newStart) => _newStart = newStart;

        internal int NewLines { get; private set; }

        internal int Inserted { get; private set; }

        internal int Removed { get; private set; }

        internal int Replaced { get; private set; }

        internal bool Contains(int line) => line >= _newStart && line - _newStart < NewLines;

        internal void Add(string line)
        {
            switch (line.Length == 0 ? '\0' : line[0])
            {
                case '+':
                    NewLines++;
                    _runInserted++;
                    break;
                case '-':
                    _runRemoved++;
                    break;
                case ' ':
                    NewLines++;
                    CloseRun();
                    break;
                case '\\':
                    break;
                default:
                    // Anything else is not part of the file on either side, but it does end a run of changes.
                    CloseRun();
                    break;
            }
        }

        internal void CloseRun()
        {
            Inserted += _runInserted;
            Removed += _runRemoved;
            Replaced += Math.Min(_runInserted, _runRemoved);
            _runInserted = 0;
            _runRemoved = 0;
        }
    }
}
