using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Says what a publish would send to the host and what it would leave, for one comparison.
/// </summary>
/// <remarks>
/// A plan is computed and not stored, and it has no clock: it is valid for as long as the same comparison gives the
/// same digest. A publish computes the plan again and refuses when the digest differs, so the scope and the choice
/// cannot differ between a preview and a publish.
/// </remarks>
/// <param name="Index">The index the plan is for.</param>
/// <param name="DossierId">The one dossier the plan is for, or <see langword="null"/> for the whole index.</param>
/// <param name="PublishMine">
/// For one dossier that changed in both places: whether the local version goes to the host as the next revision there.
/// </param>
/// <param name="Digest">The digest of the comparison and the choice, as 64 uppercase hexadecimal characters.</param>
/// <param name="WouldSend">What a publish would send, in the order it would send it.</param>
/// <param name="WouldLeave">What differs and a publish would leave, each with the reason.</param>
/// <param name="Comparison">The comparison the plan was computed from.</param>
internal sealed record PublishPlan(IndexDestination Index, Guid? DossierId, bool PublishMine, string Digest,
    IReadOnlyList<TransferStep> WouldSend, IReadOnlyList<TransferStep> WouldLeave, IndexComparison Comparison)
{
    /// <summary>
    /// Gets the plan as the one string that a publish takes.
    /// </summary>
    public string Text => PublishPlanText.Write(new(Index, DossierId, PublishMine, Digest));
}

/// <summary>
/// Holds what the text of a plan names: the address, the choice and the digest.
/// </summary>
/// <param name="Index">The index the plan is for.</param>
/// <param name="DossierId">The one dossier the plan is for, or <see langword="null"/> for the whole index.</param>
/// <param name="PublishMine">Whether the local version of a dossier that changed in both places goes to the host.</param>
/// <param name="Digest">The digest of the comparison and the choice, as 64 uppercase hexadecimal characters.</param>
internal sealed record PublishPlanReference(IndexDestination Index, Guid? DossierId, bool PublishMine, string Digest);

/// <summary>
/// Writes and reads the one string that carries a plan from a preview to a publish.
/// </summary>
/// <remarks>
/// The form is <c>publish-v1.{choice}.{digest}@{address}</c>: the choice is <c>mine</c> or <c>plain</c>, the digest is
/// 64 hexadecimal characters, and the address is that of an index or of one dossier. Reading checks the form only.
/// </remarks>
internal static class PublishPlanText
{
    private const string Prefix = "publish-v1.";
    private const string Mine = "mine";
    private const string Plain = "plain";
    private const int DigestLength = 64;

    /// <summary>
    /// Writes a plan as one string.
    /// </summary>
    /// <param name="plan">The address, the choice and the digest.</param>
    /// <returns>The text of the plan.</returns>
    internal static string Write(PublishPlanReference plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        string address = plan.DossierId is { } dossier
            ? IndexAddress.OfDossier(plan.Index.WorkspaceId, plan.Index.ShortKey, dossier)
            : IndexAddress.OfIndex(plan.Index.WorkspaceId, plan.Index.ShortKey);
        return $"{Prefix}{(plan.PublishMine ? Mine : Plain)}.{plan.Digest}@{address}";
    }

    /// <summary>
    /// Reads the text of a plan.
    /// </summary>
    /// <param name="text">The text a caller gave.</param>
    /// <returns>What the text names, or <see langword="null"/> when it does not have the form of a plan.</returns>
    internal static PublishPlanReference? Read(string? text)
    {
        if (text is null || !text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        int at = text.IndexOf('@', StringComparison.Ordinal);
        string[] head = at < 0 ? [] : text[Prefix.Length..at].Split('.');
        if (head is not [Mine or Plain, { Length: DigestLength } digest] || !digest.All(Uri.IsHexDigit))
        {
            return null;
        }

        string address = text[(at + 1)..];
        bool mine = head[0] == Mine;
        if (IndexAddress.ReadDossier(address) is { } dossier)
        {
            return new(dossier.Index, dossier.DossierId, mine, digest);
        }

        return IndexAddress.ReadIndex(address) is { } index ? new(index, null, mine, digest) : null;
    }
}
