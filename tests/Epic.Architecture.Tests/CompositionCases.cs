namespace Epic.Architecture.Tests;

/// <summary>
/// Expected wire names are independent literals; module descriptors are checked against them.
/// </summary>
internal static class CompositionCases
{
    internal static readonly IReadOnlyDictionary<string, string[]> Tools = new Dictionary<string, string[]>
    {
        ["reviews"] = ["reviews_catalog", "findings_register", "findings_get", "findings_query", "flags_register", "reviews_list", "reviews_pull_request_review", "reviews_pull_request_detail"],
        ["prompt-assistance"] = ["prompt_select_instruction", "prompt_evaluate", "prompt_efficiency_metrics"]
    };
    internal static readonly IReadOnlyDictionary<string, string[]> Actions = new Dictionary<string, string[]>
    {
        ["reviews"] = ["reviews.register", "reviews.read", "reviews.query"],
        ["prompt-assistance"] = ["prompt.select-instruction", "prompt.evaluate", "prompt.metrics.read", "prompt.improve"]
    };
    internal static readonly IReadOnlyDictionary<string, string> Assemblies = new Dictionary<string, string>
    {
        ["reviews"] = "Epic.Labs.Reviews", ["prompt-assistance"] = "Epic.PromptAssistance"
    };
    internal static readonly IReadOnlyDictionary<string, string> Resources = new Dictionary<string, string>
    {
        ["reviews"] = "findings_recent", ["prompt-assistance"] = "prompt_metrics"
    };
    internal static Dictionary<string, object?> ValidArguments(string tool) => tool switch
    {
        "reviews_catalog" => new() { ["workspaceId"] = new Guid("10000000-0000-0000-0000-000000000001") },
        "findings_register" => new() { ["request"] = new { operationKey = "operation-29", title = "Title 31", shortDescription = "Description 43", ownerReference = "owner-17", repositoryId = new Guid("10000000-0000-0000-0000-000000000001"), repositoryKey = "repo-19", revisionId = "revision-23", evidenceSchemaVersion = 1, severity = "High", reportBase64 = "" } },
        "prompt_evaluate" => new() { ["request"] = new { prompt = "Verify the required behavior and return the requested output." } },
        "prompt_select_instruction" => new() { ["prompt"] = "Verify the required behavior and return the requested output." },
        _ => throw new ArgumentOutOfRangeException(nameof(tool))
    };
}
