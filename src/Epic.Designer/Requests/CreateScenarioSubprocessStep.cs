using Epic.Designer.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// One new step of a subprocess, in a request that creates a scenario.
/// </summary>
/// <param name="Reference">Key of the step within the request, which a requirement link names.</param>
/// <param name="Label">Short label of the step.</param>
/// <param name="Description">What happens at the step.</param>
/// <param name="Position">Position among the steps and child flows of the subprocess, from 0.</param>
public sealed record CreateScenarioSubprocessStep(string Reference, string Label, string Description, int Position)
{
    /// <summary>
    /// Gets the step as the service takes it.
    /// </summary>
    /// <returns>The step.</returns>
    public ScenarioStepInput ToPlan() => new(Reference, Label, Description, Position);
}
