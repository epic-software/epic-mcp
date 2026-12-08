using Epic.Primitives;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;

namespace Epic.Reviews.Findings;

/// <summary>
/// Admits public request data through domain invariants before registration can change storage.
/// </summary>
public static class FindingRequestMapper
{
    /// <summary>
    /// Converts caller fields into validated registration facts without persisting them.
    /// </summary>
    /// <param name="request">The caller's untrusted registration fields.</param>
    /// <returns>Facts ready for repository admission and registration.</returns>
    /// <exception cref="ArgumentNullException">The request is null.</exception>
    /// <exception cref="ReviewValidationException">A required field, report or evidence relationship is invalid.</exception>
    /// <remarks>Reports must already contain valid UTF-8 and CRLF. Repository membership remains the service's responsibility.</remarks>
    public static FindingRegistration Admit(RegisterFindingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ReviewAdmission.Admit(() =>
        {
            if (request.RepositoryId == Guid.Empty)
            {
                throw new InputRuleException("A repository ID is required.", nameof(request));
            }

            var operationKey = new OperationKey(request.OperationKey);
            var owner = new OwnerReference(request.OwnerReference);
            RevisionReference reference = RevisionReferences.For(request.RepositoryKey, request.RevisionId);
            InputRuleException.RequireValue(request.ReportBase64, nameof(request));
            byte[] report;
            try
            {
                report = Convert.FromBase64String(request.ReportBase64);
            }
            catch (FormatException error)
            {
                throw new InputRuleException("Report must be valid base64.", nameof(request), error);
            }

            ConcernContent content = EvidencePayloadMapper.ToContent(request.OptionalEvidence ?? new(), request.Title, request.ShortDescription, request.Severity);
            var revision = new ConcernContentRevision(reference, request.EvidenceSchemaVersion, content, report, request.BlockMetadata);
            return new FindingRegistration(operationKey, owner, revision, request.RepositoryId, request.PullRequest is { } pullRequest ? PullRequestPayloadMapper.ToDomain(pullRequest) : null);
        });
    }
}
