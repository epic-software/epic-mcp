namespace Epic.Mcp.Hosting;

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
