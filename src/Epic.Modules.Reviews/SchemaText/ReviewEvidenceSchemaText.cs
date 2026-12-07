using Epic.Reviews.Contracts;
using Epic.Mcp;

namespace Epic.Modules.Reviews.SchemaText;

/// <summary>
/// Holds what a model reads for the members of the records in <c>Epic.Reviews.Contracts/ReviewEvidence.cs</c>.
/// </summary>
internal static class ReviewEvidenceSchemaText
{
    /// <summary>
    /// Gets the text per member.
    /// </summary>
    internal static SchemaDescriptions Descriptions { get; } = new()
    {
        { (Reporter value) => value.DisplayName, "Name of the person or tool that reported the concern." },
        { (Reporter value) => value.Initials, "Short initials to show, or null." },
        { (Reporter value) => value.ExternalSubject, "The reporter's identity in an outside system, or null." },

        { (ReviewEvidence value) => value.Reporter, "Who reported the concern, or null when not supplied." },
        { (ReviewEvidence value) => value.ClaimAssessment, "What the evidence supports, what is inferred and what remains uncertain; null when not supplied." },
        { (ReviewEvidence value) => value.CodeExcerpts, "Exact code excerpts in order; null when unknown, empty when there are none." },
        { (ReviewEvidence value) => value.ChainOfEvents, "Ordered steps from trigger to consequence; null when unknown." },
        { (ReviewEvidence value) => value.Reproduction, "The reproduction plan, runs and verification; null when none was supplied." },
        { (ReviewEvidence value) => value.Citations, "Cited sources in order; null when unknown, empty when there are none." },

        { (ReviewPresentation value) => value.PrimaryCodeExcerptId, "ID of the code excerpt to show first, or null." },
        { (ReviewPresentation value) => value.ClaimRationale, "Why the claim holds, as an imported review stated it; null when none." },
        { (ReviewPresentation value) => value.Likelihood, "How likely the concern is, as an imported review stated it; null when none." },

        { (EvidenceRevision value) => value.Id, "ID of the evidence revision." },
        { (EvidenceRevision value) => value.RepositoryKey, "Short key of the repository that scopes the revision ID." },
        { (EvidenceRevision value) => value.Title, "Short title of the concern." },
        { (EvidenceRevision value) => value.Description, "The concern and its consequence." },
        { (EvidenceRevision value) => value.Severity, "How severe the concern is." },
        { (EvidenceRevision value) => value.Evidence, "The authored evidence." },
        { (EvidenceRevision value) => value.Presentation, "Display choices taken over from an imported review." },

        { (ChainStep value) => value.Description, "What happens in this step." },
        { (ChainStep value) => value.CodeExcerptId, "ID of the code excerpt that shows the step, or null." },

        { (CodeExcerpt value) => value.Id, "ID of the excerpt that chain steps refer to, or null." },
        { (CodeExcerpt value) => value.RepositoryKey, "Short key of the repository that holds the file." },
        { (CodeExcerpt value) => value.Path, "File path relative to the repository root." },
        { (CodeExcerpt value) => value.SourceLines, "The line range as authored, such as 12-18; null for the whole file." },
        { (CodeExcerpt value) => value.StartLine, "Line number of the first line of text, counted from 1; null when unknown." },
        { (CodeExcerpt value) => value.Text, "The exact source text." },
        { (CodeExcerpt value) => value.Commit, "Full Git commit SHA the excerpt was taken from." },
        { (CodeExcerpt value) => value.HighlightedRanges, "Line ranges to highlight inside the excerpt." },

        { (LineRange value) => value.StartLine, "First line, counted from 1." },
        { (LineRange value) => value.EndLine, "Last line, inclusive." },

        { (ReproductionEvidence value) => value.Plan, "Environment, preconditions, steps and expected result." },
        { (ReproductionEvidence value) => value.Runs, "Runs that took place, in order; null when the run history is unknown, empty when none ran." },
        { (ReproductionEvidence value) => value.Verification, "Verification observations; null when unknown." },

        { (ExecutionEvidence value) => value.Outcome, "Result of the run." },
        { (ExecutionEvidence value) => value.SuppliedBy, "Who or what ran it, or null." },
        { (ExecutionEvidence value) => value.Output, "The exact output of the run, or null." },

        { (VerificationEvidence value) => value.Id, "ID of the observation within the evidence." },
        { (VerificationEvidence value) => value.RevisionRepositoryKey, "Repository key of the evidence revision the observation verifies." },
        { (VerificationEvidence value) => value.RevisionId, "ID of the evidence revision the observation verifies." },
        { (VerificationEvidence value) => value.SourceRepositoryKey, "Repository key of the source the observation was made against." },
        { (VerificationEvidence value) => value.SourceCommit, "Full Git commit SHA the observation was made against." },
        { (VerificationEvidence value) => value.Outcome, "What the verification concluded." },
        { (VerificationEvidence value) => value.Location, "The file and lines the observation concerns, or null." },
        { (VerificationEvidence value) => value.RecordedAt, "When the observation was recorded, as an ISO 8601 time; null when unknown." },
        { (VerificationEvidence value) => value.ReproductionDate, "When the concern was reproduced, as an ISO 8601 time; null when unknown." },
        { (VerificationEvidence value) => value.SuppliedAuthority, "Who vouches for the observation, or null." },
        { (VerificationEvidence value) => value.Preconditions, "Conditions that held, or null." },
        { (VerificationEvidence value) => value.Scope, "What the observation covers, or null." },

        { (VerificationLocation value) => value.RepositoryKey, "Short key of the repository that holds the file." },
        { (VerificationLocation value) => value.Commit, "Full Git commit SHA." },
        { (VerificationLocation value) => value.Path, "File path relative to the repository root." },
        { (VerificationLocation value) => value.SourceLines, "The line range as authored, or null for the whole file." },

        { (Citation value) => value.Reference, "Where the source is: an address, a document name or a standard and section." },
        { (Citation value) => value.Description, "Why the source is relevant, or null." },
        { (Citation value) => value.Captures, "Exact passages taken from the source, or null." },

        { (Capture value) => value.Passage, "Exact passage quoted from the source." },
        { (Capture value) => value.SuppliedBy, "Who or what supplied the passage, or null." }
    };
}
