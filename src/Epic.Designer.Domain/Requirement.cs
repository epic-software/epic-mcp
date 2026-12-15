using System.Security.Cryptography;
using System.Text;

namespace Epic.Designer.Domain;

/// <summary>
/// Shares one authored requirement across every step that adopts it in a workspace.
/// </summary>
public sealed record Requirement
{
    /// <summary>
    /// Preserves the readable canonical identity across wording edits.
    /// </summary>
    public string Id { get; }

    /// <summary>
    /// Supplies the current business requirement.
    /// </summary>
    public string Description { get; }

    /// <summary>
    /// Retains nonblank wording under a stable identity.
    /// </summary>
    public Requirement(string id, string description)
    {
        Id = NormalizeId(id);
        Description = DefinitionRules.Text(description, "Requirement description", required: true);
    }

    /// <summary>
    /// Makes lookup and uniqueness agree for differently cased caller input.
    /// </summary>
    public static string NormalizeId(string id) => DefinitionRules.Text(id, "Requirement ID", 200, true).ToUpperInvariant();

    /// <summary>
    /// Pins the exact UTF-8 wording reviewed by an edit or implementation update.
    /// </summary>
    public static string VersionOf(string description) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(description)));

    /// <summary>
    /// Hexadecimal letter case does not change the digest of the reviewed wording.
    /// </summary>
    /// <param name="description">The wording currently stored.</param>
    /// <param name="expectedVersion">The version supplied by the editor.</param>
    /// <returns>Whether the editor reviewed the current wording.</returns>
    public static bool MatchesVersion(string description, string expectedVersion) =>
        string.Equals(VersionOf(description), expectedVersion, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Retains one source of traceability, including when the step stops adopting the requirement.
/// </summary>
public sealed record StepRequirement(Guid WorkspaceId, Guid StepId, string RequirementId, DateTimeOffset? UnlinkedAtUtc);
