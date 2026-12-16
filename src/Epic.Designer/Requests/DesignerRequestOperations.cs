using Epic.Designer.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// Groups the application operations that the request types of Designer run on, for one storage.
/// </summary>
/// <remarks>
/// The pipeline hands this to the handler of a request type with each request. The handler calls one operation of a
/// service through <see cref="Requests"/>, which commits what the operation wrote with the record of the request.
/// </remarks>
/// <param name="Definitions">Edits domains, concepts, fields and relationships.</param>
/// <param name="Processes">Edits scenarios and process flows.</param>
/// <param name="ScenarioCreation">Previews and creates a scenario with its flows, steps and requirement links.</param>
/// <param name="Requirements">Edits shared requirements and links them to steps.</param>
/// <param name="Requests">Runs one operation of a service as a recorded request.</param>
public sealed record DesignerRequestOperations(IDesignerDefinitions Definitions, IDesignerProcesses Processes,
    IDesignerScenarioCreation ScenarioCreation, IDesignerRequirements Requirements, IDesignerRequestStore Requests);
