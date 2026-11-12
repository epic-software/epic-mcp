namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Keeps the fixed provider query beside the operation and response types it supports.
/// </summary>
internal static class PullRequestQueries
{
    /// <summary>
    /// Allows each connection to finish paging without rereading the other connection.
    /// </summary>
    internal const string ReviewEvidence = """
        query ReviewEvidence(
          $owner: String!, $repo: String!, $number: Int!,
          $threads: String, $checks: String,
          $readThreads: Boolean!, $readChecks: Boolean!
        ) {
          repository(owner: $owner, name: $repo) {
            pullRequest(number: $number) {
              headRefOid
              baseRefOid
              comments { totalCount }
              reviewDecision
              baseRef {
                branchProtectionRule {
                  requiresApprovingReviews
                  requiredApprovingReviewCount
                  requiresStatusChecks
                  requiredStatusCheckContexts
                  requiresConversationResolution
                }
              }
              reviewThreads(first: 100, after: $threads) @include(if: $readThreads) {
                nodes { isResolved comments { totalCount } }
                pageInfo { hasNextPage endCursor }
              }
              commits(last: 1) @include(if: $readChecks) {
                nodes {
                  commit {
                    statusCheckRollup {
                      contexts(first: 100, after: $checks) {
                        nodes {
                          ... on CheckRun {
                            name
                            status
                            conclusion
                            isRequired(pullRequestNumber: $number)
                            checkSuite { app { databaseId } }
                          }
                          ... on StatusContext {
                            context
                            state
                            isRequired(pullRequestNumber: $number)
                          }
                        }
                        pageInfo { hasNextPage endCursor }
                      }
                    }
                  }
                }
              }
            }
          }
        }
        """;
}
