using System.Reflection;
using System.Text.Json.Serialization.Metadata;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Domain.Verification;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// Lists the frozen name and position of every member that a stored review document holds.
/// </summary>
/// <remarks>
/// Each stored name stands next to the member that holds its value, so renaming a domain or contract member is
/// a compile error in this file until the pair is updated, and the stored name stays the same. A member without
/// an entry fails the first read or write instead of silently changing what is stored. Changing a stored name,
/// an order or an encoding needs a migration of the retained rows and an update of the stored-format test
/// vectors.
/// </remarks>
internal static class StoredDocumentContract
{
    /// <summary>
    /// The stored name of the single member of a value that wraps one text.
    /// </summary>
    internal const string ValueName = "Value";

    private static readonly Dictionary<Type, StoredMember[]> s_members = new()
    {
        [typeof(ConcernContent)] =
        [
            new("Title", nameof(ConcernContent.Title)),
            new("ShortDescription", nameof(ConcernContent.ShortDescription)),
            new("Severity", nameof(ConcernContent.Severity)),
            new("Reporter", nameof(ConcernContent.Reporter)),
            new("CodeExcerpts", nameof(ConcernContent.CodeExcerpts)),
            new("ClaimAssessment", nameof(ConcernContent.ClaimAssessment)),
            new("ChainOfEvents", nameof(ConcernContent.ChainOfEvents)),
            new("ReproductionReport", nameof(ConcernContent.ReproductionReport)),
            new("Citations", nameof(ConcernContent.Citations))
        ],
        [typeof(Reporter)] =
        [
            new("DisplayName", nameof(Reporter.DisplayName)),
            new("Initials", nameof(Reporter.Initials)),
            new("ExternalSubject", nameof(Reporter.ExternalSubject))
        ],
        [typeof(CodeExcerpt)] =
        [
            new("CodeReference", nameof(CodeExcerpt.CodeReference)),
            new("Text", nameof(CodeExcerpt.Text)),
            new("Id", nameof(CodeExcerpt.Id), OmitWhenNull: true)
        ],
        [typeof(CodeReference)] =
        [
            new("RepositoryKey", nameof(CodeReference.RepositoryKey)),
            new("Commit", nameof(CodeReference.Commit)),
            new("Path", nameof(CodeReference.Path)),
            new("Lines", nameof(CodeReference.Lines))
        ],
        [typeof(RepositoryKey)] = [new(ValueName, nameof(RepositoryKey.Value))],
        [typeof(LineRange)] = [new(ValueName, nameof(LineRange.Value))],
        [typeof(RevisionId)] = [new(ValueName, nameof(RevisionId.Value))],
        [typeof(VerificationObservationId)] = [new(ValueName, nameof(VerificationObservationId.Value))],
        [typeof(VerificationOutcome)] = [new(ValueName, nameof(VerificationOutcome.Value))],
        [typeof(ClaimAssessment)] = [new("Text", nameof(ClaimAssessment.Text))],
        [typeof(ChainOfEventsStep)] =
        [
            new("Description", nameof(ChainOfEventsStep.Description)),
            new("CodeExcerptId", nameof(ChainOfEventsStep.CodeExcerptId))
        ],
        [typeof(ReproductionReport)] =
        [
            new("Plan", nameof(ReproductionReport.Plan)),
            new("ExecutionRuns", nameof(ReproductionReport.ExecutionRuns)),
            new("Verification", nameof(ReproductionReport.Verification))
        ],
        [typeof(ExecutionRun)] =
        [
            new("Outcome", nameof(ExecutionRun.Outcome)),
            new("SuppliedBy", nameof(ExecutionRun.SuppliedBy)),
            new("Output", nameof(ExecutionRun.Output))
        ],
        [typeof(VerificationObservation)] =
        [
            new("Id", nameof(VerificationObservation.Id)),
            new("ConcernContentRevisionId", nameof(VerificationObservation.ConcernContentRevisionId)),
            new("SourcePin", nameof(VerificationObservation.SourcePin)),
            new("Outcome", nameof(VerificationObservation.Outcome)),
            new("RecordedAt", nameof(VerificationObservation.RecordedAt)),
            new("ReproductionDate", nameof(VerificationObservation.ReproductionDate)),
            new("SuppliedAuthority", nameof(VerificationObservation.SuppliedAuthority)),
            new("Preconditions", nameof(VerificationObservation.Preconditions)),
            new("Scope", nameof(VerificationObservation.Scope))
        ],
        [typeof(RevisionReference)] =
        [
            new("Scope", nameof(RevisionReference.Scope)),
            new("RevisionId", nameof(RevisionReference.RevisionId))
        ],
        [typeof(RepositoryAdmissionScope)] = [new("RepositoryKey", nameof(RepositoryAdmissionScope.RepositoryKey))],
        [typeof(SourcePin)] =
        [
            new("RepositoryKey", nameof(SourcePin.RepositoryKey)),
            new("Commit", nameof(SourcePin.Commit)),
            new("CodeReference", nameof(SourcePin.CodeReference))
        ],
        [typeof(Citation)] =
        [
            new("Reference", nameof(Citation.Reference)),
            new("Description", nameof(Citation.Description)),
            new("Captures", nameof(Citation.Captures))
        ],
        [typeof(DocumentCapture)] =
        [
            new("Passage", nameof(DocumentCapture.Passage)),
            new("SuppliedBy", nameof(DocumentCapture.SuppliedBy))
        ],
        [typeof(FlagHostedRepository)] =
        [
            new("Provider", nameof(FlagHostedRepository.Provider)),
            new("Organization", nameof(FlagHostedRepository.Organization)),
            new("NativeRepositoryId", nameof(FlagHostedRepository.NativeRepositoryId)),
            new("ServiceUrl", nameof(FlagHostedRepository.ServiceUrl)),
            new("CommitUrl", nameof(FlagHostedRepository.CommitUrl), OmitWhenNull: true)
        ],
        [typeof(PullRequestRepository)] =
        [
            new("Provider", nameof(PullRequestRepository.Provider)),
            new("Organization", nameof(PullRequestRepository.Organization)),
            new("NativeRepositoryId", nameof(PullRequestRepository.NativeRepositoryId))
        ],
        [typeof(Contracts.FindingCommentReceipt)] =
        [
            new("operationKey", nameof(Contracts.FindingCommentReceipt.OperationKey)),
            new("findingId", nameof(Contracts.FindingCommentReceipt.FindingId)),
            new("revisionId", nameof(Contracts.FindingCommentReceipt.RevisionId)),
            new("body", nameof(Contracts.FindingCommentReceipt.Body)),
            new("placement", nameof(Contracts.FindingCommentReceipt.Placement)),
            new("status", nameof(Contracts.FindingCommentReceipt.Status)),
            new("comment", nameof(Contracts.FindingCommentReceipt.Comment)),
            new("message", nameof(Contracts.FindingCommentReceipt.Message)),
            new("postedAt", nameof(Contracts.FindingCommentReceipt.PostedAt))
        ],
        [typeof(Contracts.FindingIssueReceipt)] =
        [
            new("operationKey", nameof(Contracts.FindingIssueReceipt.OperationKey)),
            new("findingId", nameof(Contracts.FindingIssueReceipt.FindingId)),
            new("revisionId", nameof(Contracts.FindingIssueReceipt.RevisionId)),
            new("title", nameof(Contracts.FindingIssueReceipt.Title)),
            new("body", nameof(Contracts.FindingIssueReceipt.Body)),
            new("confirmedVisibility", nameof(Contracts.FindingIssueReceipt.ConfirmedVisibility)),
            new("status", nameof(Contracts.FindingIssueReceipt.Status)),
            new("issue", nameof(Contracts.FindingIssueReceipt.Issue)),
            new("message", nameof(Contracts.FindingIssueReceipt.Message)),
            new("openedAt", nameof(Contracts.FindingIssueReceipt.OpenedAt)),
            new("repositoryUrl", nameof(Contracts.FindingIssueReceipt.RepositoryUrl), OmitWhenNull: true)
        ],
        [typeof(IssueReferenceDto)] =
        [
            new("repository", nameof(IssueReferenceDto.Repository)),
            new("number", nameof(IssueReferenceDto.Number)),
            new("issueId", nameof(IssueReferenceDto.IssueId)),
            new("webUrl", nameof(IssueReferenceDto.WebUrl))
        ],
        [typeof(CommentAnchorDto)] =
        [
            new("path", nameof(CommentAnchorDto.Path)),
            new("startLine", nameof(CommentAnchorDto.StartLine)),
            new("endLine", nameof(CommentAnchorDto.EndLine)),
            new("sourceRevision", nameof(CommentAnchorDto.SourceRevision))
        ],
        [typeof(CommentReferenceDto)] =
        [
            new("pullRequest", nameof(CommentReferenceDto.PullRequest)),
            new("kind", nameof(CommentReferenceDto.Kind)),
            new("commentId", nameof(CommentReferenceDto.CommentId)),
            new("threadId", nameof(CommentReferenceDto.ThreadId))
        ],
        [typeof(PullRequestLocatorDto)] =
        [
            new("repository", nameof(PullRequestLocatorDto.Repository)),
            new("reference", nameof(PullRequestLocatorDto.Reference))
        ],
        [typeof(ProviderRepositoryDto)] =
        [
            new("provider", nameof(ProviderRepositoryDto.Provider)),
            new("organization", nameof(ProviderRepositoryDto.Organization)),
            new("nativeRepositoryId", nameof(ProviderRepositoryDto.NativeRepositoryId))
        ]
    };

    // Members that are derived from stored values and are never stored themselves.
    private static readonly Dictionary<Type, string[]> s_derivedMembers = new()
    {
        [typeof(CodeExcerpt)] = [nameof(CodeExcerpt.LineCount)]
    };

    /// <summary>
    /// Applies the frozen names and their order to the serialization contract of one stored type.
    /// </summary>
    /// <param name="info">The contract that the serializer built from the members of the type.</param>
    /// <exception cref="InvalidOperationException">
    /// The type has no entry, one of its members has no stored name, or a listed member no longer exists.
    /// </exception>
    internal static void Pin(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object)
        {
            return;
        }

        if (!s_members.TryGetValue(info.Type, out StoredMember[]? members))
        {
            throw new InvalidOperationException($"{info.Type.Name} has no stored document contract.");
        }

        string[] derived = s_derivedMembers.GetValueOrDefault(info.Type, []);
        int pinned = 0;
        foreach (JsonPropertyInfo property in info.Properties.ToArray())
        {
            string member = (property.AttributeProvider as MemberInfo)?.Name ?? property.Name;
            if (derived.Contains(member))
            {
                info.Properties.Remove(property);
                continue;
            }

            int index = Array.FindIndex(members, candidate => candidate.Member == member);
            if (index < 0)
            {
                throw new InvalidOperationException($"{info.Type.Name}.{member} has no stored name.");
            }

            property.Name = members[index].Stored;
            property.Order = index;
            if (members[index].OmitWhenNull)
            {
                property.ShouldSerialize = static (_, value) => value is not null;
            }

            pinned++;
        }

        if (pinned != members.Length)
        {
            throw new InvalidOperationException($"{info.Type.Name} no longer has every member its stored document lists.");
        }
    }

    private sealed record StoredMember(string Stored, string Member, bool OmitWhenNull = false);
}
