using System.Globalization;

namespace Epic.Reviews;

/// <summary>
/// Formats and reads the short identities that people use for Findings and Flags.
/// </summary>
/// <remarks>The number is assigned by storage. The text form is defined here and nowhere else.</remarks>
public static class ReviewDisplayIds
{
    private const string FindingPrefix = "FND-";
    private const string FlagPrefix = "FLG-";

    /// <summary>
    /// Formats the display identity of a Finding.
    /// </summary>
    /// <param name="number">The number storage assigned.</param>
    /// <returns>The prefix FND- and the number, padded to at least four digits.</returns>
    public static string Finding(long number) => string.Create(CultureInfo.InvariantCulture, $"{FindingPrefix}{number:D4}");

    /// <summary>
    /// Formats the display identity of a Flag.
    /// </summary>
    /// <param name="number">The number storage assigned.</param>
    /// <returns>The prefix FLG- and the number, padded to at least four digits.</returns>
    public static string Flag(long number) => string.Create(CultureInfo.InvariantCulture, $"{FlagPrefix}{number:D4}");

    /// <summary>
    /// Reads the number from the display identity of a Finding.
    /// </summary>
    /// <param name="text">Caller-supplied identity text. May be null.</param>
    /// <param name="number">The number, or zero when the text is not a Finding display identity.</param>
    /// <returns>True when the text is the prefix, in any letter case, followed by a number.</returns>
    public static bool TryParseFinding(string? text, out long number)
    {
        number = 0;
        return text is not null
            && text.StartsWith(FindingPrefix, StringComparison.OrdinalIgnoreCase)
            && long.TryParse(text.AsSpan(FindingPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out number);
    }
}
