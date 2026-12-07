using Epic.Mcp;
using Epic.Reviews.Contracts.Evidence;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in the <c>Epic.Reviews.Contracts/Evidence</c> folder.
/// </summary>
internal static class EvidenceSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (CapturePayload value) => value.Passage, "Exact passage quoted from the cited source, unchanged." },
        { (CapturePayload value) => value.SuppliedBy, "Who or what supplied the passage, such as a tool or a person; null when unknown." },

        { (ChainOfEventsStepPayload value) => value.Description, "What happens in this step, from the trigger toward the consequence." },
        { (ChainOfEventsStepPayload value) => value.CodeExcerptId, "The id of the code excerpt in codeExcerpts that shows this step; null when no excerpt applies." },

        { (CitationPayload value) => value.Reference, "Where the source is: an address, a document name or a standard and section." },
        { (CitationPayload value) => value.Description, "Why the source is relevant to the concern; null when not stated." },
        { (CitationPayload value) => value.Captures, "Exact passages taken from the source; null when none were captured." },

        { (CodeExcerptPayload value) => value.Reference, "Where the excerpt is: repository key, commit, file path and lines." },
        { (CodeExcerptPayload value) => value.Text, "The exact source text of the excerpt, unchanged." },
        { (CodeExcerptPayload value) => value.Id, "Your own short id for the excerpt, unique within this evidence, so chain-of-events steps can refer to it; null when no step refers to it." },

        { (CodeLocationPayload value) => value.RepositoryKey, "Short key of the repository that holds the file, from workspace_catalog; its name when it has no short key." },
        { (CodeLocationPayload value) => value.Commit, "Full Git commit SHA the location refers to." },
        { (CodeLocationPayload value) => value.Path, "File path relative to the repository root, with forward slashes." },
        { (CodeLocationPayload value) => value.Lines, "Line range in that file, such as 12-18 or 42; null for the whole file." },

        { (EvidencePayload value) => value.Reporter, "Reporter attribution when supplied by the source." },
        { (EvidencePayload value) => value.CodeExcerpts, "Exact relevant code with repository key, commit, file and line range. Give excerpts IDs to reference them from the chain of events." },
        { (EvidencePayload value) => value.ClaimAssessment, "Explain what the evidence supports, what is inferred and what remains uncertain." },
        { (EvidencePayload value) => value.ChainOfEvents, "Ordered steps from the trigger to the consequence. Link each step to its code excerpt when available." },
        { (EvidencePayload value) => value.ReproductionReport, "Preconditions, exact reproduction steps and expected behavior, plus observed results and outputs from runs that took place." },
        { (EvidencePayload value) => value.Citations, "Relevant sources with exact captures and attribution when available." },

        { (ExecutionPayload value) => value.Outcome, "Result of the run, exactly one of: Reproduced, NotReproduced, Inconclusive, Blocked, NotRun." },
        { (ExecutionPayload value) => value.SuppliedBy, "Who or what ran it, such as a tool or a person; null when unknown." },
        { (ExecutionPayload value) => value.Output, "The exact output of the run, unchanged; null when none was captured." },

        { (ObservationPayload value) => value.Id, "Your own id for this observation, unique within the evidence." },
        { (ObservationPayload value) => value.RevisionRepositoryKey, "Repository key of the evidence revision the observation verifies." },
        { (ObservationPayload value) => value.RevisionId, "ID of the evidence revision the observation verifies." },
        { (ObservationPayload value) => value.SourceRepositoryKey, "Repository key of the source the observation was made against." },
        { (ObservationPayload value) => value.SourceCommit, "Full Git commit SHA the observation was made against." },
        { (ObservationPayload value) => value.Outcome, "What the verification concluded, in your words." },
        { (ObservationPayload value) => value.Location, "The file and lines the observation concerns; null when it concerns no single place." },
        { (ObservationPayload value) => value.RecordedAt, "When the observation was recorded, as an ISO 8601 time; null when unknown." },
        { (ObservationPayload value) => value.ReproductionDate, "When the concern was reproduced for this observation, as an ISO 8601 time; null when it was not or the time is unknown." },
        { (ObservationPayload value) => value.SuppliedAuthority, "Who vouches for the observation, such as a person or a tool; null when unknown." },
        { (ObservationPayload value) => value.Preconditions, "Conditions that held when the observation was made; null when none were recorded." },
        { (ObservationPayload value) => value.Scope, "What the observation covers and what it leaves out; null when not stated." },

        { (ReporterPayload value) => value.DisplayName, "Name of the person or tool that reported the concern." },
        { (ReporterPayload value) => value.Initials, "Short initials to show for the reporter; null when none." },
        { (ReporterPayload value) => value.ExternalSubject, "The reporter's identity in an outside system, such as an account name; null when none." },

        { (ReproductionPayload value) => value.Plan, "Include the environment, preconditions, commands or numbered steps, and expected result." },
        { (ReproductionPayload value) => value.ExecutionRuns, "Report only observed executions with actual outcomes and outputs. Use an empty array if none ran and null if run history is unknown." },
        { (ReproductionPayload value) => value.Verification, "Include verification observations with their source revision and provenance when available." }
    };
}
