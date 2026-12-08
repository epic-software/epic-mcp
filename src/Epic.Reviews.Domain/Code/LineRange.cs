using System.Globalization;

namespace Epic.Reviews.Domain.Code;

/// <summary>
/// Retains an authored line range exactly and reads its bounds when it uses the numeric convention.
/// </summary>
/// <remarks>
/// Immutable and safe for concurrent reads. Equality is ordinal and type-specific. No trimming occurs.
/// The numeric convention is "N" or "N-M": one-based, inclusive, without signs, spaces or leading zeros.
/// Any other authored text is retained and has no bounds.
/// </remarks>
public sealed record LineRange
{
    /// <summary>
    /// Preserves the authored range text without rewriting it.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Rejects absent values without adding a format restriction.
    /// </summary>
    /// <param name="value">Nonblank authored text, retained exactly.</param>
    /// <exception cref="ReviewRuleException">The value is null, empty or whitespace.</exception>
    public LineRange(string value) => Value = DomainGuard.Text(value, nameof(value));

    /// <summary>
    /// Reads the first and last line when the range follows the numeric convention.
    /// </summary>
    /// <param name="startLine">The first line, one-based, or zero when the range has no bounds.</param>
    /// <param name="endLine">The last line, inclusive, or zero when the range has no bounds.</param>
    /// <returns>
    /// True for "N" (a single line) and for "N-M" with M not before N, where both are positive and fit in 32 bits.
    /// False for every other text, including "L10-L12", "12-10", "0" and "007".
    /// </returns>
    public bool TryGetBounds(out int startLine, out int endLine)
    {
        startLine = 0;
        endLine = 0;
        ReadOnlySpan<char> text = Value;
        int separator = text.IndexOf('-');
        ReadOnlySpan<char> first = separator < 0 ? text : text[..separator];
        if (!TryReadLine(first, out int start))
        {
            return false;
        }

        int end = start;
        if (separator >= 0 && (!TryReadLine(text[(separator + 1)..], out end) || end < start))
        {
            return false;
        }

        startLine = start;
        endLine = end;
        return true;
    }

    private static bool TryReadLine(ReadOnlySpan<char> text, out int line)
    {
        line = 0;
        return text.Length > 0 && text[0] is >= '1' and <= '9'
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out line);
    }
}
