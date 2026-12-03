namespace Epic.Testing;

public sealed class EpicRequirementAttribute(string id) : PropertyAttribute("Requirement", id)
{
    public string Id => Value;
}
