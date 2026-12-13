using System.Globalization;
using System.Text;
using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Writes the things of a fetch or a publish in words: how many of each kind, and what a person calls them.
/// </summary>
/// <remarks>
/// A receipt, a preview and the question to the person count with this one class, so the three never differ in what
/// they say about the same things.
/// </remarks>
internal static class TransferWords
{
    /// <summary>
    /// The most characters of one name that a sentence shows.
    /// </summary>
    internal const int MaxNameLength = 60;

    /// <summary>
    /// How many things a sentence gives the reason of, at most.
    /// </summary>
    internal const int MaxReasons = 3;

    // The order in which a run goes, which is also the order in which a sentence names the kinds.
    private static readonly (PairedKind Kind, string One, string Many)[] s_kinds =
    [
        (PairedKind.Index, "index", "indexes"),
        (PairedKind.Folder, "folder", "folders"),
        (PairedKind.Document, "document", "documents"),
        (PairedKind.Dossier, "dossier", "dossiers")
    ];

    /// <summary>
    /// Gets the kinds of things in the order a run handles them.
    /// </summary>
    internal static IEnumerable<PairedKind> Kinds => s_kinds.Select(kind => kind.Kind);

    /// <summary>
    /// Gets the word for one thing of a kind, or for several.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="several">True for the plural.</param>
    /// <returns>The word in lower case, such as <c>dossier</c> or <c>dossiers</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a known kind.</exception>
    internal static string NameOf(PairedKind kind, bool several = false)
    {
        foreach ((PairedKind known, string one, string many) in s_kinds)
        {
            if (known == kind)
            {
                return several ? many : one;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(kind));
    }

    /// <summary>
    /// Says why things were left, by name.
    /// </summary>
    /// <param name="steps">The steps that were left, in the order of the run.</param>
    /// <returns>
    /// One line such as <c>big.md: The host refused this request as too large.</c>, with at most
    /// <see cref="MaxReasons"/> things and the number of the others.
    /// </returns>
    internal static string Reasons(IEnumerable<TransferStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        TransferStep[] left = [.. steps];
        string line = string.Join(' ', left.Take(MaxReasons).Select(step => $"{OneLine(step.Name)}: {step.Reason}"));
        int others = left.Length - MaxReasons;
        return others <= 0 ? line : $"{line} And {others.ToString(CultureInfo.InvariantCulture)} more.";
    }

    /// <summary>
    /// Counts steps by kind, in the order of a run.
    /// </summary>
    /// <param name="steps">The steps to count.</param>
    /// <returns>The counts, such as <c>1 folder, 2 documents and 1 dossier</c>, or an empty text when there is no step.</returns>
    internal static string Count(IEnumerable<TransferStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        var counts = steps.GroupBy(step => step.Kind).ToDictionary(group => group.Key, group => group.Count());
        string[] parts =
        [
            .. s_kinds.Where(kind => counts.ContainsKey(kind.Kind))
                .Select(kind => $"{counts[kind.Kind].ToString(CultureInfo.InvariantCulture)} {(counts[kind.Kind] == 1 ? kind.One : kind.Many)}")
        ];
        return parts.Length < 2 ? string.Concat(parts) : $"{string.Join(", ", parts[..^1])} and {parts[^1]}";
    }

    /// <summary>
    /// Makes a name fit for one line of a sentence.
    /// </summary>
    /// <remarks>
    /// A title or a filename is text that somebody else may have written. In a question to the person it must not
    /// break the line, run on or turn the reading order around. So white space and control characters become one
    /// space, characters that only format text are left out, and a long name is cut between two characters.
    /// </remarks>
    /// <param name="name">The name as it is stored.</param>
    /// <returns>The name on one line, at most <see cref="MaxNameLength"/> characters and three periods.</returns>
    internal static string OneLine(string? name)
    {
        var line = new StringBuilder();
        bool gap = false;
        foreach (char character in name ?? "")
        {
            if (char.IsWhiteSpace(character) || char.IsControl(character))
            {
                gap = line.Length > 0;
                continue;
            }

            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.Format)
            {
                continue;
            }

            if (gap)
            {
                line.Append(' ');
                gap = false;
            }

            line.Append(character);
        }

        if (line.Length <= MaxNameLength)
        {
            return line.ToString();
        }

        int length = char.IsHighSurrogate(line[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        return line.ToString(0, length).TrimEnd() + "...";
    }
}
