namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that removes the relationship at a role. The target names the relationship and the
/// precondition its version. A request type needs an input with at least one member, so the request can say why the
/// relationship goes.
/// </summary>
/// <param name="Reason">Why the relationship goes, for the person who reads the receipt, or <see langword="null"/> for no reason.</param>
public sealed record RemoveRelationshipInput(string? Reason = null);
