using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Says what a publish would send and what it would leave, from one comparison and the choice of the person.
/// </summary>
/// <remarks>
/// The plan is a function of what it is given: it reads no storage and writes nothing. Its digest covers the host, the
/// address, the choice and every thing of the comparison, so a change in either place within the scope gives another
/// digest, and the plan of a preview cannot be run on another host or another state than the one the person saw. It also
/// covers the title and the description that would go with an index or a document and the digest of each document
/// that would be sent. A restore can reuse a document's ID with different bytes.
/// </remarks>
internal static class PublishPlanner
{
    private const string Layout = "publish-v3";
    private const string MineTag = "epic-index-publish-mine-v1";

    /// <summary>
    /// Names the dossiers whose sources decide whether a publish sends them: those it would send, when the comparison
    /// left a document that one of them may name.
    /// </summary>
    /// <param name="comparison">The comparison the plan is computed from.</param>
    /// <param name="publishMine">Whether the local version of a dossier that changed in both places goes to the host.</param>
    /// <returns>The IDs of the dossiers to read the sources of; empty when no source can be left.</returns>
    internal static IReadOnlyList<Guid> DossiersToCheck(IndexComparison comparison, bool publishMine)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        return !comparison.WorkspaceOnTheHost || !comparison.Things.Any(IsLeftDocument)
            ? []
            : [.. comparison.Things.Where(thing => IsSent(thing, publishMine)).Select(thing => Guid.Parse(thing.Id))];
    }

    /// <summary>
    /// Computes the plan of a publish.
    /// </summary>
    /// <param name="comparison">The comparison of the index, or of one dossier with its sources.</param>
    /// <param name="publishMine">
    /// For one dossier that changed in both places: whether the local version goes to the host as the next revision
    /// there.
    /// </param>
    /// <param name="sources">
    /// For each dossier of <see cref="DossiersToCheck"/>, the IDs of the documents that its newest local revision
    /// names as sources.
    /// </param>
    /// <returns>
    /// What would be sent, in the order index, folders, documents, dossiers, and what would be left with the reason.
    /// A thing that is only on the host is in neither list.
    /// </returns>
    internal static PublishPlan Plan(IndexComparison comparison, bool publishMine, IReadOnlyDictionary<Guid, IReadOnlyList<string>> sources)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        ArgumentNullException.ThrowIfNull(sources);
        List<TransferStep> send = [];
        List<TransferStep> leave = [];
        var leftDocuments = comparison.Things.Where(IsLeftDocument)
            .ToDictionary(thing => thing.Id, thing => thing.Name, StringComparer.Ordinal);
        foreach (PairedThing thing in comparison.Things.Where(thing =>
            thing.State is not (PairedState.Same or PairedState.OnlyOnHost) && thing.HeldOnly != PairedState.OnlyOnHost))
        {
            TransferStep step = thing.ToStep(thing.Kind == PairedKind.Dossier ? thing.HostRevision : null);
            if (!comparison.WorkspaceOnTheHost)
            {
                leave.Add(step.Left(PairingTexts.NoWorkspaceOnTheHost));
            }
            else if (WhyLeft(thing, publishMine, sources, leftDocuments) is { } reason)
            {
                leave.Add(step.Left(reason));
            }
            else
            {
                send.Add(step with { Revision = RevisionToSend(thing) });
            }
        }

        return new(comparison.Index, comparison.DossierId, publishMine, Digest(comparison, publishMine), send, leave, comparison);
    }

    /// <summary>
    /// Turns a plan into one that sends nothing, for a host that cannot take what the plan would send.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="reason">Why the host cannot take it.</param>
    /// <returns>The plan with each thing that it would send among those it would leave, with the reason.</returns>
    internal static PublishPlan LeaveAll(PublishPlan plan, string reason)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan with { WouldSend = [], WouldLeave = [.. plan.WouldSend.Select(step => step.Left(reason)), .. plan.WouldLeave] };
    }

    /// <summary>
    /// Derives the ID of the revision that carries the local version of a dossier to the host when both places changed
    /// it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The ID follows from the dossier and its newest revision on this PC, whose content the new revision holds. So a
    /// plan that is computed again names the same revision, and a save that is repeated is answered as a repeat.
    /// </para>
    /// <para>
    /// The newest revision of the host has no part in it. A publish can store the revision on the host and stop before
    /// this PC saves it. The newest revision of the host is then another one than the plan knew, and the host is
    /// recognized as the holder of this version only because the ID follows from what this PC still holds.
    /// </para>
    /// <para>
    /// It is the first 16 bytes of a SHA-256 digest, marked as a UUID of version 8.
    /// </para>
    /// </remarks>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <param name="localRevision">Its newest revision on this PC.</param>
    /// <returns>The ID of the new revision.</returns>
    internal static Guid RevisionOfMine(Guid dossierId, Guid localRevision)
    {
        Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes($"{MineTag}/{dossierId:D}/{localRevision:D}"), digest);
        Span<byte> id = digest[..16];
        id[6] = (byte)((id[6] & 0x0F) | 0x80);
        id[8] = (byte)((id[8] & 0x3F) | 0x80);
        return new Guid(id, bigEndian: true);
    }

    /// <summary>
    /// Computes the digest of a comparison and a choice.
    /// </summary>
    /// <param name="comparison">The comparison.</param>
    /// <param name="publishMine">The choice for a dossier that changed in both places.</param>
    /// <returns>The SHA-256 digest of the canonical text, as 64 uppercase hexadecimal characters.</returns>
    internal static string Digest(IndexComparison comparison, bool publishMine)
    {
        ArgumentNullException.ThrowIfNull(comparison);
        var text = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(text))
        {
            // The canonical text: one JSON object with its members in this order and the things in theirs.
            writer.WriteStartObject();
            writer.WriteString("layout", Layout);
            writer.WriteString("host", comparison.HostAddress);
            writer.WriteString("signIn", comparison.SignIn);
            writer.WriteString("address", comparison.DossierId is { } dossier
                ? IndexAddress.OfDossier(comparison.Index.WorkspaceId, comparison.Index.ShortKey, dossier)
                : IndexAddress.OfIndex(comparison.Index.WorkspaceId, comparison.Index.ShortKey));
            writer.WriteBoolean("publishMine", publishMine);
            writer.WriteBoolean("onThisPc", comparison.OnThisPc);
            writer.WriteBoolean("onTheHost", comparison.OnTheHost);
            writer.WriteBoolean("workspaceOnThisPc", comparison.WorkspaceOnThisPc);
            writer.WriteBoolean("workspaceOnTheHost", comparison.WorkspaceOnTheHost);
            writer.WriteStartArray("things");
            foreach (PairedThing thing in comparison.Things)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", thing.Kind.ToString());
                writer.WriteString("id", thing.Id);
                writer.WriteString("name", thing.Name);
                writer.WriteString("state", thing.State.ToString());
                writer.WriteString("localRevision", thing.LocalRevision?.ToString("D"));
                writer.WriteString("hostRevision", thing.HostRevision?.ToString("D"));
                writer.WriteString("folder", thing.Folder);
                if (thing is { State: PairedState.OnlyLocal, Details: { } details })
                {
                    // What a publish would send with it. A thing that the host holds gets neither, so a change of them there
                    // or here is no change of the plan.
                    writer.WriteString("title", details.Title);
                    writer.WriteString("description", details.Description);
                }

                if (thing.DocumentDigest is { } digest)
                {
                    writer.WriteString("documentDigest", digest);
                }

                if (thing.IsTooLargeForTheHost)
                {
                    // Another limit of the host gives another plan, so the person sees what is left before it is left.
                    writer.WriteBoolean("tooLarge", true);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return IndexRequestFingerprint.Digest(text.WrittenSpan);
    }

    // Why a publish leaves a thing that differs, or null when it sends it.
    private static string? WhyLeft(PairedThing thing, bool publishMine, IReadOnlyDictionary<Guid, IReadOnlyList<string>> sources,
        Dictionary<string, string> leftDocuments)
    {
        if (thing.State == PairedState.Clash)
        {
            return thing.Note ?? PairingTexts.Clashes;
        }

        if (thing.IsTooLargeForTheHost)
        {
            return PairingTexts.TooLargeForTheHost;
        }

        if (thing.Kind != PairedKind.Dossier)
        {
            return null;
        }

        if (!IsSent(thing, publishMine))
        {
            return thing.State == PairedState.HostAhead ? PairingTexts.HostIsAhead : PairingTexts.ChangedInBoth;
        }

        string[] left = sources.TryGetValue(Guid.Parse(thing.Id), out IReadOnlyList<string>? named)
            ? [.. named.Where(leftDocuments.ContainsKey).Select(id => leftDocuments[id])]
            : [];
        return left.Length == 0 ? null : PairingTexts.NamesLeftSources(left);
    }

    // The revision a dossier gets on the host: its newest local one, or a new one that follows the newest of the host.
    private static Guid? RevisionToSend(PairedThing thing) => thing switch
    {
        { Kind: PairedKind.Dossier, State: PairedState.ChangedInBoth, LocalRevision: { } local } => RevisionOfMine(Guid.Parse(thing.Id), local),
        { Kind: PairedKind.Dossier } => thing.LocalRevision,
        _ => null
    };

    private static bool IsSent(PairedThing thing, bool publishMine) => thing.Kind == PairedKind.Dossier
        && (thing.State is PairedState.OnlyLocal or PairedState.LocalAhead || (publishMine && thing.State == PairedState.ChangedInBoth));

    private static bool IsLeftDocument(PairedThing thing) =>
        thing is { Kind: PairedKind.Document, State: PairedState.Clash } or { Kind: PairedKind.Document, IsTooLargeForTheHost: true };
}
