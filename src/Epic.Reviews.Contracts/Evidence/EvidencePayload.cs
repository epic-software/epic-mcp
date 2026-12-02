using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Pins the wire and storage shape of optional authored evidence independently of the domain types.
/// </summary>
public sealed record EvidencePayload(
    [property: Description("Reporter attribution when supplied by the source.")] ReporterPayload? Reporter = null,
    [property: Description("Exact relevant code with repository key, commit, file and line range. Give excerpts IDs to reference them from the chain of events.")] CodeExcerptPayload[]? CodeExcerpts = null,
    [property: Description("Explain what the evidence supports, what is inferred and what remains uncertain.")] string? ClaimAssessment = null,
    [property: Description("Ordered steps from the trigger to the consequence. Link each step to its code excerpt when available.")] ChainOfEventsStepPayload[]? ChainOfEvents = null,
    [property: Description("Preconditions, exact reproduction steps and expected behavior, plus observed results and outputs from runs that took place.")] ReproductionPayload? ReproductionReport = null,
    [property: Description("Relevant sources with exact captures and attribution when available.")] CitationPayload[]? Citations = null);
