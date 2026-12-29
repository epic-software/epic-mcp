using System.Buffers;
using System.Text;
using Epic.Designer.Contracts;

namespace Epic.Designer;

/// <summary>
/// Bounds the texts that a host stores and shows to other people.
/// </summary>
/// <remarks>
/// A reader gets what a writer stored, so a text has a stated length and shows as it is written: it has no control
/// character that a page would hide and no character that changes the order in which the text around it is read.
/// </remarks>
internal static class StoredText
{
    /// <summary>
    /// The most characters of a name, a key or a title.
    /// </summary>
    internal const int MaximumLabel = 400;

    /// <summary>
    /// The most characters of a free text: a summary, gaps, an explanation or a reason.
    /// </summary>
    internal const int MaximumProse = 2000;

    /// <summary>
    /// The most characters of an address.
    /// </summary>
    internal const int MaximumAddress = 4000;

    // Bidirectional embeddings, overrides and isolates.
    private const string Reordering = "\u202A\u202B\u202C\u202D\u202E\u2066\u2067\u2068\u2069";

    // Characters that show nothing and mean nothing in a sentence. Joiners and direction marks stay: scripts and emoji need them.
    private const string Invisible = "\u200B\u2028\u2029\u2060\u2061\u2062\u2063\u2064\u206A\u206B\u206C\u206D\u206E\u206F\uFEFF\uFFF9\uFFFA\uFFFB";

    private static readonly SearchValues<char> s_reordering = SearchValues.Create(Reordering);
    private static readonly SearchValues<char> s_hidden = SearchValues.Create(Reordering + Invisible);

    /// <summary>
    /// Requires a name, a key or a title: one line of at most <see cref="MaximumLabel"/> characters.
    /// </summary>
    internal static string Label(string? value, string label) => OneLine(value, label, MaximumLabel);

    /// <summary>
    /// Requires an address: one line of at most <see cref="MaximumAddress"/> characters.
    /// </summary>
    internal static string Address(string? value, string label) => OneLine(value, label, MaximumAddress);

    /// <summary>
    /// Requires a free text of at most <see cref="MaximumProse"/> characters, which can have lines and tabs.
    /// </summary>
    internal static string Prose(string? value, string label)
    {
        string text = DesignerRules.Text(value, label);
        return text.Length <= MaximumProse && Shows(text)
            ? text
            : throw new DesignerValidationException($"{label} must be at most {MaximumProse} characters, without control characters other than a " +
                "newline and a tab, and without characters that are invisible or change the reading direction.");
    }

    /// <summary>
    /// Admits a free text that can be left out.
    /// </summary>
    internal static string? OptionalProse(string? value, string label) => string.IsNullOrWhiteSpace(value) ? null : Prose(value, label);

    /// <summary>
    /// Requires a path or a branch, whose own rules bound its length, to show as it is.
    /// </summary>
    internal static void RequirePath(string? value, string label)
    {
        if (value is not null && (value.Any(char.IsControl) || !Shows(value)))
        {
            throw new DesignerValidationException($"{label} has a character that is invisible or changes the reading direction, so it cannot be recorded.");
        }
    }

    /// <summary>
    /// Requires the exact text of code lines to have no control character other than a tab and those of a line ending, and
    /// nothing that changes the reading direction.
    /// </summary>
    internal static void RequireExcerpt(string? value)
    {
        if (value is not null && (value.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t'))
            || value.AsSpan().ContainsAny(s_reordering)))
        {
            throw new DesignerValidationException("The source text has a control character or one that changes the reading direction. " +
                "Record the assessment without the source text.");
        }
    }

    /// <summary>
    /// Makes a title that a provider gave fit to store: without the characters that <see cref="Label"/> refuses, and
    /// cut to its length.
    /// </summary>
    internal static string TitleOf(string title)
    {
        var shown = new StringBuilder(title.Length);
        foreach (Rune rune in title.EnumerateRunes())
        {
            if (rune != Rune.ReplacementChar && !Hides(rune))
            {
                shown.Append(Rune.IsControl(rune) ? " " : rune.ToString());
            }
        }

        string text = shown.ToString().Trim();
        if (text.Length <= MaximumLabel)
        {
            return text.Length == 0 ? "Untitled" : text;
        }

        int end = char.IsHighSurrogate(text[MaximumLabel - 4]) ? MaximumLabel - 4 : MaximumLabel - 3;
        return text[..end] + "...";
    }

    private static string OneLine(string? value, string label, int maximum)
    {
        string text = DesignerRules.Text(value, label);
        return text.Length <= maximum && !text.Any(char.IsControl) && Shows(text)
            ? text
            : throw new DesignerValidationException($"{label} must be at most {maximum} characters, without control characters and without " +
                "characters that are invisible or change the reading direction.");
    }

    // A carriage return is part of a line ending or it is a control character like another.
    private static bool Shows(string text)
    {
        for (int index = 0; index < text.Length; index++)
        {
            if (!Rune.TryGetRuneAt(text, index, out Rune rune) || Hides(rune)
                || Rune.IsControl(rune) && rune.Value is not ('\n' or '\t')
                && !(rune.Value == '\r' && index + 1 < text.Length && text[index + 1] == '\n'))
            {
                return false;
            }

            index += rune.Utf16SequenceLength - 1;
        }

        return true;
    }

    private static bool Hides(Rune rune) => rune.IsBmp ? s_hidden.Contains((char)rune.Value) : rune.Value is >= 0xE0000 and <= 0xE007F;
}
