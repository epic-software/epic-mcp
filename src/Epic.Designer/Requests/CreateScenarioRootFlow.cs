using Epic.Designer.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// The new root flow of a request that creates a scenario, with its steps and all of its subprocesses.
/// </summary>
/// <remarks>
/// It holds what <see cref="ScenarioRootFlowInput"/> holds. The schema of a contract names each record once, so a
/// subprocess has a step record of its own and this record cannot reuse the one of the service.
/// </remarks>
/// <param name="Reference">Key of the root flow within the request.</param>
/// <param name="Name">Name of the root flow.</param>
/// <param name="Steps">Steps of the root flow, or <see langword="null"/> for none.</param>
/// <param name="Subprocesses">Every new child flow, or <see langword="null"/> for none.</param>
public sealed record CreateScenarioRootFlow(string Reference, string Name, ScenarioStepInput[]? Steps = null,
    CreateScenarioSubprocess[]? Subprocesses = null)
{
    /// <summary>
    /// Gets the root flow as the service takes it.
    /// </summary>
    /// <returns>The root flow.</returns>
    public ScenarioRootFlowInput ToPlan() =>
        new(Reference, Name, Steps, Subprocesses?.Select(subprocess => subprocess.ToPlan()).ToArray());
}
