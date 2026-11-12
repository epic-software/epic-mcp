namespace Epic.Providers.Contracts.PullRequests;

/// <summary>Lets the composition root route a checkout to its pull request provider.</summary>
public interface IPullRequestProviderQueryService : IPullRequestQueryService
{
    /// <summary>Recognizes a Git origin before reading credentials or making a request.</summary>
    bool CanHandleOrigin(string origin);
}
