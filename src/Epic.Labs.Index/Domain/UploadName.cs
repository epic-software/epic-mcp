namespace Epic.Labs.Index.Domain;

/// <summary>
/// Keeps names usable as individual Windows path segments.
/// </summary>
internal static class UploadName
{
    private const string InvalidCharacters = "<>:\"/\\|?*";
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$"
    };

    /// <summary>
    /// Rejects ambiguous names before they can be used as filesystem segments.
    /// </summary>
    internal static void Validate(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        if (value != value.Trim() || value.EndsWith('.') ||
            value.Any(character => char.IsControl(character) || InvalidCharacters.Contains(character)))
        {
            throw new ArgumentException("Use a single Windows-safe name.", parameterName);
        }

        var firstDot = value.IndexOf('.');
        var stem = (firstDot < 0 ? value : value[..firstDot]).TrimEnd(' ');
        if (Reserved.Contains(stem) || IsNumberedDevice(stem))
            throw new ArgumentException("Windows device names cannot be used.", parameterName);
    }

    private static bool IsNumberedDevice(string stem) =>
        stem.Length == 4 &&
        (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
         stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
        "123456789\u00b9\u00b2\u00b3".Contains(stem[3]);
}
