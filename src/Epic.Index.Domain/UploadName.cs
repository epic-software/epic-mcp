namespace Epic.Index.Domain;

/// <summary>
/// Keeps catalog names subject to one Windows-safe naming policy.
/// </summary>
internal static class UploadName
{
    private const string InvalidCharacters = "<>:\"/\\|?*";
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"
    };

    /// <summary>
    /// Keeps index keys, folder labels and upload filenames consistent across clients.
    /// </summary>
    /// <param name="value">The name to check.</param>
    /// <param name="member">The input member that carries the name, reported with a broken rule.</param>
    /// <exception cref="IndexRuleException">
    /// The value is null or blank, has surrounding whitespace, ends in a period, contains a control or forbidden
    /// filename character, or has a reserved device stem. Names are checked without changing their spelling.
    /// </exception>
    internal static void Validate(string value, string member)
    {
        IndexRuleException.RequireText(value, member);
        if (value != value.Trim() || value.EndsWith('.') ||
            value.Any(character => char.IsControl(character) || InvalidCharacters.Contains(character)))
        {
            throw new IndexRuleException("Use a single Windows-safe name.", member);
        }

        var firstDot = value.IndexOf('.');
        var stem = (firstDot < 0 ? value : value[..firstDot]).TrimEnd(' ');
        if (Reserved.Contains(stem) || IsNumberedDevice(stem))
        {
            throw new IndexRuleException("Windows device names cannot be used.", member);
        }
    }

    private static bool IsNumberedDevice(string stem) =>
        stem.Length == 4 &&
        (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
         stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
        "123456789\u00b9\u00b2\u00b3".Contains(stem[3]);
}
