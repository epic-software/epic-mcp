namespace Epic.Connectors.Ado.TestCases;

/// <summary>
/// Reads test cases with their steps from Azure DevOps.
/// </summary>
public interface ITestCaseRetriever
{
    /// <summary>
    /// Retrieves the test cases and expands their shared steps.
    /// </summary>
    /// <param name="testCaseIds">Test case work item ids as text.</param>
    /// <param name="cancellationToken">Cancels the underlying requests.</param>
    /// <returns>One test case per distinct id.</returns>
    /// <exception cref="InvalidOperationException">An id is not a Test Case, or a referenced item is not Shared Steps.</exception>
    /// <exception cref="FormatException">An id is not an integer.</exception>
    Task<IReadOnlyList<TestCaseInfo>> RetrieveAsync(IReadOnlyCollection<string> testCaseIds, CancellationToken cancellationToken);
}
