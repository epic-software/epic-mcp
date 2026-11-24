using System.Text.RegularExpressions;

namespace Epic.Mcp.Host;

/// <summary>
/// Carries a stable composition error code while retaining the original failure for local diagnosis.
/// </summary>
/// <param name="code">Stable MODxxx classification.</param>
/// <param name="message">Operator-readable context without secrets.</param>
/// <param name="inner">Original failure, or null when validation detected the defect directly.</param>
public sealed class ModuleException(string code, string message, Exception? inner = null)
    : Exception($"{code}: {message}", inner)
{
    /// <summary>
    /// Exposes the stable classification independently of message wording.
    /// </summary>
    public string Code { get; } = code;
}

/// <summary>
/// Rejects deployment typos instead of silently changing operator intent.
/// </summary>
public static partial class ModuleSelection
{
    [GeneratedRegex("^[a-z][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex Identifier();

    /// <summary>
    /// Keeps Workspace available while selecting optional feature modules.
    /// </summary>
    /// <param name="value">Comma-separated lowercase IDs; null, empty or whitespace selects Workspace only.</param>
    /// <returns>Trimmed, unique identifiers in ordinal order. Catalog validation resolves known IDs later.</returns>
    /// <exception cref="ModuleException">MOD002 for duplicate IDs or MOD003 for invalid tokens; no module code executes.</exception>
    public static IReadOnlyList<string> Parse(string? value) => Parse(value, out _);

    /// <summary>
    /// Separates the explicit selection from the modules required by the backend.
    /// </summary>
    public static IReadOnlyList<string> Parse(string? value, out IReadOnlyList<string> requested)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            requested = [];
            return ["workspace"];
        }

        var selected = new HashSet<string>(StringComparer.Ordinal);
        string[] tokens = value.Split(',', StringSplitOptions.TrimEntries);
        foreach (var id in tokens)
        {
            if (!Identifier().IsMatch(id))
            {
                throw new ModuleException("MOD003", "Malformed module selection.");
            }

            if (!selected.Add(id))
            {
                throw new ModuleException("MOD002", $"Duplicate module '{id}'.");
            }
        }
        requested = tokens;
        selected.Add("workspace");
        return selected.Order(StringComparer.Ordinal).ToArray();
    }
}
