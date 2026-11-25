using Epic.Reviews.Contracts.Issues;

namespace Epic.Modules.Reviews;

/// <summary>
/// Names one provider that can open issues, and the origins it answers for.
/// </summary>
/// <remarks>
/// It is separate from <see cref="PullRequestProviderRegistration"/>: a provider that reads pull requests does
/// not have to open issues. A provider without this registration is reported as unsupported.
/// </remarks>
/// <param name="HandlesOrigin">Tells, without reading credentials, whether a Git origin belongs to the provider.</param>
/// <param name="Issues">The provider's issue service.</param>
public sealed record IssueProviderRegistration(Func<string, bool> HandlesOrigin, IRepositoryIssueService Issues);
