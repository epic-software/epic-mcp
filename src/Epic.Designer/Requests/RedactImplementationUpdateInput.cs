namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that removes source text from an assessment. The target names the assessment.
/// </summary>
/// <param name="Location">The place of the code location in the recorded order, from 1; left out for every location.</param>
/// <param name="Reason">Why the text goes, for the receipt.</param>
public sealed record RedactImplementationUpdateInput(int? Location = null, string? Reason = null);
