using Epic.Primitives;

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
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="InputRuleException">
    /// The value is blank, has surrounding whitespace, ends in a period, contains a control or forbidden
    /// filename character, or has a reserved device stem. Names are checked without changing their spelling.
    /// </exception>
    internal static void Validate(string value, string parameterName)
    {
        InputRuleException.RequireText(value, parameterName);
        if (value != value.Trim() || value.EndsWith('.') ||
            value.Any(character => char.IsControl(character) || InvalidCharacters.Contains(character)))
        {
            throw new InputRuleException("Use a single Windows-safe name.", parameterName);
        }

        var firstDot = value.IndexOf('.');
        var stem = (firstDot < 0 ? value : value[..firstDot]).TrimEnd(' ');
        if (Reserved.Contains(stem) || IsNumberedDevice(stem))
        {
            throw new InputRuleException("Windows device names cannot be used.", parameterName);
        }
    }

    private static bool IsNumberedDevice(string stem) =>
        stem.Length == 4 &&
        (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
         stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
        "123456789\u00b9\u00b2\u00b3".Contains(stem[3]);
}
