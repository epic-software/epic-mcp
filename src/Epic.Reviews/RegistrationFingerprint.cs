using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Computes the fingerprints that decide whether a repeated operation key carries the same request.
/// </summary>
/// <remarks>
/// Every layout is frozen and written field by field, so renaming or reordering a property of a command,
/// contract or domain type cannot change the fingerprint of a retained operation. The Finding and the comment
/// layout reproduce byte for byte what earlier builds produced through serializer reflection. A change to a layout makes every
/// retained operation key look like a different request; it needs a new version and a test vector, and the
/// old layout must stay available for retained rows.
/// </remarks>
public static class RegistrationFingerprint
{
    /// <summary>
    /// Fingerprints a Finding registration over owner, scope, revision identity, digest and pull request identity.
    /// </summary>
    /// <param name="registration">The admitted registration facts.</param>
    /// <returns>A 32-byte SHA-256 hash of layout version 1.</returns>
    /// <exception cref="ArgumentNullException">The registration is null.</exception>
    public static byte[] ForFinding(FindingRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("Version", 1);
            writer.WriteString("Owner", registration.Owner.Value);
            writer.WriteString("Repository", registration.Revision.Reference.Scope.RepositoryKey.Value);
            writer.WriteString("RepositoryId", registration.RepositoryId);
            writer.WriteString("Revision", registration.Revision.Reference.RevisionId.Value);
            writer.WriteString("Digest", registration.Revision.Digest);
            // An absent pull request is omitted, not written as null.
            if (registration.PullRequest is { } pullRequest)
            {
                PullRequestRepository target = pullRequest.TargetRepository;
                writer.WriteStartObject("PullRequest");
                writer.WriteStartObject("TargetRepository");
                writer.WriteString("Provider", target.Provider);
                writer.WriteString("Organization", target.Organization);
                writer.WriteString("NativeRepositoryId", target.NativeRepositoryId);
                writer.WriteEndObject();
                writer.WriteString("Reference", pullRequest.Reference);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return SHA256.HashData(buffer.WrittenSpan);
    }

    /// <summary>
    /// Fingerprints a comment publication over its scope, exact text, placement and target pull request.
    /// </summary>
    /// <param name="command">The publication intent.</param>
    /// <param name="target">The pull request the comment is sent to.</param>
    /// <returns>A 32-byte SHA-256 hash of the unversioned first layout.</returns>
    /// <exception cref="ArgumentNullException">The command or the target is null.</exception>
    public static byte[] ForComment(PostFindingComment command, PullRequestLocatorDto target)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(target);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("command");
            writer.WriteString("workspaceId", command.WorkspaceId);
            writer.WriteString("findingId", command.FindingId);
            writer.WriteString("revisionId", command.RevisionId);
            writer.WriteString("operationKey", command.OperationKey);
            writer.WriteString("body", command.Body);
            if (command.Placement is { } placement)
            {
                writer.WriteStartObject("placement");
                writer.WriteString("path", placement.Path);
                writer.WriteNumber("startLine", placement.StartLine);
                writer.WriteNumber("endLine", placement.EndLine);
                writer.WriteString("sourceRevision", placement.SourceRevision);
                writer.WriteEndObject();
            }
            else
            {
                writer.WriteNull("placement");
            }

            writer.WriteEndObject();
            writer.WriteStartObject("target");
            writer.WriteStartObject("repository");
            writer.WriteString("provider", target.Repository.Provider);
            writer.WriteString("organization", target.Repository.Organization);
            writer.WriteString("nativeRepositoryId", target.Repository.NativeRepositoryId);
            writer.WriteEndObject();
            writer.WriteString("reference", target.Reference);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return SHA256.HashData(buffer.WrittenSpan);
    }

    /// <summary>
    /// Fingerprints the intent to open an issue over its scope, exact title and text, the confirmed visibility
    /// and the target repository.
    /// </summary>
    /// <param name="command">The intent to open the issue.</param>
    /// <param name="repository">The provider identity of the repository the issue is sent to.</param>
    /// <returns>A 32-byte SHA-256 hash of layout version 1.</returns>
    /// <exception cref="ArgumentNullException">The command or the repository is null.</exception>
    public static byte[] ForIssue(OpenFindingIssue command, ProviderRepositoryDto repository)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(repository);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteString("workspaceId", command.WorkspaceId);
            writer.WriteString("findingId", command.FindingId);
            writer.WriteString("revisionId", command.RevisionId);
            writer.WriteString("operationKey", command.OperationKey);
            writer.WriteString("title", command.Title);
            writer.WriteString("body", command.Body);
            // The name is written out, so renaming or reordering the enum cannot change a retained fingerprint.
            writer.WriteString("confirmedVisibility", command.ConfirmedVisibility switch
            {
                RepositoryVisibility.Private => "Private",
                RepositoryVisibility.Internal => "Internal",
                RepositoryVisibility.Public => "Public",
                _ => throw new ArgumentOutOfRangeException(nameof(command), "The confirmed visibility is not defined.")
            });
            writer.WriteStartObject("repository");
            writer.WriteString("provider", repository.Provider);
            writer.WriteString("organization", repository.Organization);
            writer.WriteString("nativeRepositoryId", repository.NativeRepositoryId);
            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return SHA256.HashData(buffer.WrittenSpan);
    }
}
