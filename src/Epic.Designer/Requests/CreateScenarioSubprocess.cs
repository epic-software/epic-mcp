using Epic.Designer.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// One new subprocess of a request that creates a scenario.
/// </summary>
/// <param name="Reference">Key of the subprocess within the request.</param>
/// <param name="ParentReference">Key of the immediate parent flow within the request.</param>
/// <param name="Name">Name of the subprocess.</param>
/// <param name="Position">Position among the steps and child flows of the parent, from 0.</param>
/// <param name="Steps">Steps of the subprocess, or <see langword="null"/> for none.</param>
public sealed record CreateScenarioSubprocess(string Reference, string ParentReference, string Name, int Position,
    CreateScenarioSubprocessStep[]? Steps = null)
{
    /// <summary>
    /// Gets the subprocess as the service takes it.
    /// </summary>
    /// <returns>The subprocess.</returns>
    public ScenarioSubprocessInput ToPlan() =>
        new(Reference, ParentReference, Name, Position, Steps?.Select(step => step.ToPlan()).ToArray());
}
