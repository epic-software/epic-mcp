using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Epic.Connectors.Ado.Transport;

namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Reads the steps of a test case, or of shared steps, from the XML Azure DevOps stores them in.
/// </summary>
internal static class TestStepParser
{
    private const string StepElement = "step";
    private const string SharedStepsElement = "compref";
    private const string SharedStepsIdAttribute = "ref";
    private const string TextElement = "parameterizedString";

    /// <summary>
    /// Reads the steps in execution order.
    /// </summary>
    /// <param name="xml">The value of the steps field. May be <see langword="null"/> or empty.</param>
    /// <returns>
    /// One entry for every step and for every reference to shared steps. A reference has no text of its own;
    /// it carries the id of the shared steps work item.
    /// </returns>
    /// <remarks>
    /// Azure DevOps nests the steps that follow a reference to shared steps inside that reference, so the steps
    /// are read in document order at any depth.
    /// </remarks>
    /// <exception cref="Epic.Reviews.Contracts.PullRequests.PullRequestAccessException">
    /// The value is no XML, or a reference lacks the id of its shared steps.
    /// </exception>
    internal static IReadOnlyList<TestStep> Parse(string? xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
        {
            return [];
        }

        XElement root;
        try
        {
            root = XElement.Parse(xml);
        }
        catch (XmlException)
        {
            throw AdoFailure.InvalidResponse();
        }

        return root.Descendants()
            .Where(element => element.Name == StepElement || element.Name == SharedStepsElement)
            .Select(ToStep)
            .ToArray();
    }

    private static TestStep ToStep(XElement element)
    {
        if (element.Name == SharedStepsElement)
        {
            return int.TryParse(element.Attribute(SharedStepsIdAttribute)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int sharedStepsId)
                && sharedStepsId > 0
                    ? new TestStep(string.Empty, string.Empty, sharedStepsId)
                    : throw AdoFailure.InvalidResponse();
        }

        string[] texts = element.Elements(TextElement).Select(text => text.Value).ToArray();
        return new TestStep(texts.ElementAtOrDefault(0) ?? string.Empty, texts.ElementAtOrDefault(1) ?? string.Empty, null);
    }
}
