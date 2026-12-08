namespace Epic.Workspace.Domain;

/// <summary>
/// Applies validation shared by the Workspace model.
/// </summary>
internal static class WorkspaceGuard
{
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
    };

    /// <summary>
    /// Prevents an absent identifier from looking like a valid reference.
    /// </summary>
    /// <returns>The unchanged nonempty identity.</returns>
    /// <exception cref="WorkspaceRuleException">The identity is empty.</exception>
    internal static Guid Identity(Guid value, string parameter) =>
        value != Guid.Empty ? value : throw new WorkspaceRuleException("An identifier is required.", parameter);

    /// <summary>
    /// Keeps required text from being retained as an absent or blank value.
    /// </summary>
    /// <param name="value">The text to admit, retained verbatim.</param>
    /// <param name="rule">The rule to report, in words the supplier of the value can act on.</param>
    /// <param name="parameter">The input member that carries the text.</param>
    /// <returns>The unchanged nonblank text.</returns>
    /// <exception cref="WorkspaceRuleException">The text is null, empty or whitespace.</exception>
    internal static string Text(string value, string rule, string parameter) =>
        !string.IsNullOrWhiteSpace(value) ? value : throw new WorkspaceRuleException(rule, parameter);

    /// <summary>
    /// Keeps a checkout name usable as a single portable directory segment.
    /// </summary>
    /// <exception cref="WorkspaceRuleException">The name is absent, exceeds 100 UTF-16 characters or violates the portable directory-name policy.</exception>
    internal static void CheckoutName(string checkoutName)
    {
        const string rule = "Use a portable checkout directory name of 1 through 100 characters.";
        Text(checkoutName, rule, nameof(checkoutName));
        var dot = checkoutName.IndexOf('.');
        var stem = dot < 0 ? checkoutName : checkoutName[..dot];
        if (checkoutName.Length > 100 || checkoutName[0] == ' ' || checkoutName[^1] is ' ' or '.'
            || DeviceNames.Contains(stem.TrimEnd(' '))
            || checkoutName.Any(static c => char.IsControl(c) || "\\/:\"<>|?*".Contains(c)))
        {
            throw new WorkspaceRuleException(rule, nameof(checkoutName));
        }
    }
}
