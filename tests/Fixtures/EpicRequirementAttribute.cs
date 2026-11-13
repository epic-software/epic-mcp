using Xunit.v3;

namespace Epic.Testing;

/// <summary>
/// Keeps a canonical requirement in compiled metadata and the runner's native traits.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class EpicRequirementAttribute : Attribute, ITraitAttribute
{
    /// <summary>
    /// Rejects an empty declaration before it can become untraceable test evidence.
    /// </summary>
    public EpicRequirementAttribute(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        Id = id;
    }

    /// <summary>
    /// Identifies the requirement independently of the current test class or file.
    /// </summary>
    public string Id { get; }

    /// <inheritdoc/>
    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() => [new("Requirement", Id)];
}
