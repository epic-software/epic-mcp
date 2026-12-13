using Epic.Index;

namespace Epic.Modules.Index.Pairing;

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
