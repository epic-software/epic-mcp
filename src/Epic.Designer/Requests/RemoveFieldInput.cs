namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that removes a field. The target names the field and the precondition its version. A request
/// type needs an input with at least one member, so the request can say why the field goes.
/// </summary>
/// <param name="Reason">Why the field goes, for the person who reads the receipt, or <see langword="null"/> for no reason.</param>
public sealed record RemoveFieldInput(string? Reason = null);
