using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins that the words of the Reviews contract are the names the Azure DevOps SDK reports.
/// </summary>
/// <remarks>
/// The Azure DevOps connector passes these names through as they are, so the contract and the SDK must agree
/// without any mapping in between. A renamed SDK member shows up here first.
/// </remarks>
[Trait("Requirement", "ado-pull-request-adapters")]
public sealed class AdoVocabularyTests
{
    [Fact]
    public void Vocabulary_UsesTheNamesTheAzureDevOpsSdkReports()
    {
        Assert.Equal(PullRequestStatuses.Active, PullRequestStatus.Active.ToString());
        Assert.Equal(PullRequestStatuses.Completed, PullRequestStatus.Completed.ToString());
        Assert.Equal(PullRequestStatuses.Abandoned, PullRequestStatus.Abandoned.ToString());

        Assert.Equal(MergeStatuses.Succeeded, PullRequestAsyncStatus.Succeeded.ToString());
        Assert.Equal(MergeStatuses.Conflicts, PullRequestAsyncStatus.Conflicts.ToString());
        Assert.Equal(MergeStatuses.RejectedByPolicy, PullRequestAsyncStatus.RejectedByPolicy.ToString());
        Assert.Equal(MergeStatuses.Queued, PullRequestAsyncStatus.Queued.ToString());
        Assert.Equal(MergeStatuses.NotSet, PullRequestAsyncStatus.NotSet.ToString());

        Assert.Equal(ChangeTypes.Add, VersionControlChangeType.Add.ToString());
        Assert.Equal(ChangeTypes.Edit, VersionControlChangeType.Edit.ToString());
        Assert.Equal(ChangeTypes.Delete, VersionControlChangeType.Delete.ToString());
        Assert.Equal(ChangeTypes.Rename, VersionControlChangeType.Rename.ToString());

        Assert.Equal(PolicyStatuses.Approved, PolicyEvaluationStatus.Approved.ToString());
        Assert.Equal(PolicyStatuses.Rejected, PolicyEvaluationStatus.Rejected.ToString());
        Assert.Equal(PolicyStatuses.Running, PolicyEvaluationStatus.Running.ToString());
        Assert.Equal(PolicyStatuses.Queued, PolicyEvaluationStatus.Queued.ToString());
        Assert.Equal(PolicyStatuses.NotApplicable, PolicyEvaluationStatus.NotApplicable.ToString());
        Assert.Equal(PolicyStatuses.Broken, PolicyEvaluationStatus.Broken.ToString());
    }
}
