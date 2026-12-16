using Epic.Designer.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// The fields of a request that saves the order of one section of the scenario catalogue of a domain.
/// </summary>
/// <param name="Section">Title of the section; empty for the unnamed section.</param>
/// <param name="Order">Every scenario of the section once, in the new order, each with the version that was read.</param>
public sealed record ReorderScenariosInput(string Section, ScenarioOrderItem[] Order);
