namespace Epic.Connectors.GitHub.Repositories;

/// <summary>
/// Holds the GraphQL query of repository discovery.
/// </summary>
internal static class RepositoryQueries
{
    /// <summary>
    /// Lists the repositories that an account owns, private and empty ones included, one page at a time.
    /// </summary>
    internal const string OwnedRepositories = """
        query Repositories($owner: String!, $cursor: String) {
          repositoryOwner(login: $owner) { repositories(first: 100, after: $cursor, ownerAffiliations: OWNER) {
            nodes { fullDatabaseId name defaultBranchRef { name } url }
            pageInfo { hasNextPage endCursor }
          } }
        }
        """;
}
