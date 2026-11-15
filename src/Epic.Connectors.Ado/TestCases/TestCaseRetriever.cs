using System.Globalization;
using System.Xml.Linq;
using Epic.Connectors.Ado.Work;

namespace Epic.Connectors.Ado.TestCases;

/// <summary>
/// Retrieves test cases as work items and parses their steps, shared steps inlined.
/// </summary>
public sealed class TestCaseRetriever(IWorkItemRetriever workItems) : ITestCaseRetriever
{
    private const string TestCaseType = "Test Case";
    private const string SharedStepsType = "Shared Steps";
    private const string StepsField = "Microsoft.VSTS.TCM.Steps";

    /// <inheritdoc />
    public async Task<IReadOnlyList<TestCaseInfo>> RetrieveAsync(IReadOnlyCollection<string> testCaseIds, CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkItemInfo> testCases = await RetrieveAsync(testCaseIds, TestCaseType, cancellationToken);
        var steps = testCases.ToDictionary(item => item.Id, item => ParseSteps(item.Fields));
        var sharedIds = steps.Values.SelectMany(list => list).Select(step => step.SharedStepsId).OfType<int>().Distinct()
            .Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray();
        IReadOnlyList<WorkItemInfo> shared = sharedIds.Length == 0 ? [] : await RetrieveAsync(sharedIds, SharedStepsType, cancellationToken);
        var sharedSteps = shared.ToDictionary(item => item.Id, item => ParseSteps(item.Fields));
        return testCases.Select(item => new TestCaseInfo(item.Id, item.Title, item.State, item.AssignedTo,
            item.Fields.Where(field => field.Key != StepsField).ToDictionary(), Inline(steps[item.Id], sharedSteps))).ToArray();
    }

    private async Task<IReadOnlyList<WorkItemInfo>> RetrieveAsync(IReadOnlyCollection<string> ids, string type, CancellationToken cancellationToken)
    {
        IReadOnlyList<WorkItemInfo> items = await workItems.RetrieveAsync(new RetrieveWorkItems(ids), cancellationToken);
        WorkItemInfo? other = items.FirstOrDefault(item => item.Type != type);
        if (other is not null)
        {
            throw new InvalidOperationException($"Work item {other.Id} is a {other.Type}, not a {type}.");
        }

        return items;
    }

    private static TestStep[] ParseSteps(IReadOnlyDictionary<string, string> fields) =>
        fields.TryGetValue(StepsField, out var xml) && !string.IsNullOrWhiteSpace(xml)
            ? XElement.Parse(xml).Elements().Select(ToStep).ToArray()
            : [];

    private static TestStep ToStep(XElement element)
    {
        if (element.Name == "compref")
        {
            return new(string.Empty, string.Empty, (int)element.Attribute("ref")!);
        }

        var texts = element.Elements("parameterizedString").Select(text => text.Value).ToArray();
        return new(texts.ElementAtOrDefault(0) ?? string.Empty, texts.ElementAtOrDefault(1) ?? string.Empty, null);
    }

    private static TestStep[] Inline(IEnumerable<TestStep> steps, IReadOnlyDictionary<int, TestStep[]> sharedSteps) => steps
        .SelectMany(step => step.SharedStepsId is { } id ? sharedSteps[id].Select(shared => shared with { SharedStepsId = id }) : [step])
        .ToArray();
}
