namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that creates or edits a domain. The version that an edit read is its precondition.
/// </summary>
/// <param name="Name">Display name of the domain.</param>
/// <param name="Purpose">What the domain is for.</param>
/// <param name="ReviewStatus">Draft or Approved.</param>
/// <param name="Scope">What the domain covers, or <see langword="null"/> for none.</param>
/// <param name="Exclusions">What the domain leaves out, or <see langword="null"/> for none.</param>
/// <param name="Notes">Free notes, or <see langword="null"/> for none.</param>
public sealed record SaveDomainInput(string Name, string Purpose, string ReviewStatus, string? Scope = null, string? Exclusions = null,
    string? Notes = null);
