namespace Epic.Mcp.Hosting;

/// <summary>
/// Defers construction until the complete selection has passed validation.
/// </summary>
/// <param name="Id">The module-owned identity constant.</param>
/// <param name="Requires">Earlier registrations that must be selected.</param>
/// <param name="Create">A constructor without I/O or resource ownership.</param>
public sealed record ModuleRegistration(string Id, IReadOnlyList<string> Requires, Func<IMcpModule> Create);
