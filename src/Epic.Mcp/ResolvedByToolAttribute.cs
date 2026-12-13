namespace Epic.Mcp;

/// <summary>
/// Marks a parameter of a tool whose listed names the tool resolves itself.
/// </summary>
/// <remarks>
/// The input schema lists the names, so that a model knows them. For a marked parameter the tool boundary holds the
/// argument to its JSON type and leaves the name to the tool: a name that the tool does not offer then gets the
/// answer of the tool, in every spelling, and not the answer of the boundary in some. For a parameter without the
/// mark, the boundary refuses a name that the schema does not list.
/// </remarks>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class ResolvedByToolAttribute : Attribute;
