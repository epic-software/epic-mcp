using System.Diagnostics.CodeAnalysis;
using Epic.Primitives;

namespace Epic.Workspace.Contracts;

/// <summary>
/// Carries a validated full Git object ID in its lowercase form between Workspace and provider adapters.
/// </summary>
public sealed record GitObjectId
{
    private GitObjectId(string value) => Value = value.ToLowerInvariant();

    /// <summary>
    /// Supplies the full lowercase SHA for an exact object lookup.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Checks the syntax of a full Git object ID when a caller does not need to retain the typed value.
    /// </summary>
    public static bool IsFull([NotNullWhen(true)] string? value) => SourceIdentity.IsFullGitObjectId(value);

    /// <summary>
    /// Admits a full 40- or 64-character hexadecimal object ID and normalizes its casing.
    /// </summary>
    public static bool TryParse(string? value, [NotNullWhen(true)] out GitObjectId? objectId)
    {
        objectId = IsFull(value) ? new GitObjectId(value) : null;
        return objectId is not null;
    }
}
