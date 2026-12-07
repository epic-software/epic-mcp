namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Pins the wire and storage shape of optional authored evidence independently of the domain types.
/// </summary>
/// <param name="Reporter">Reporter attribution when supplied by the source.</param>
/// <param name="CodeExcerpts">Exact relevant code with repository key, commit, file and line range. Give excerpts IDs to reference them from the chain of events.</param>
/// <param name="ClaimAssessment">Explain what the evidence supports, what is inferred and what remains uncertain.</param>
/// <param name="ChainOfEvents">Ordered steps from the trigger to the consequence. Link each step to its code excerpt when available.</param>
/// <param name="ReproductionReport">Preconditions, exact reproduction steps and expected behavior, plus observed results and outputs from runs that took place.</param>
/// <param name="Citations">Relevant sources with exact captures and attribution when available.</param>
public sealed record EvidencePayload(
    ReporterPayload? Reporter = null,
    CodeExcerptPayload[]? CodeExcerpts = null,
    string? ClaimAssessment = null,
    ChainOfEventsStepPayload[]? ChainOfEvents = null,
    ReproductionPayload? ReproductionReport = null,
    CitationPayload[]? Citations = null);
