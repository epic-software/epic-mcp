using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;

namespace Epic.Reviews.Data.Sql.RowMappers;

/// <summary>
/// Maps comment publication receipts to rows and rows back to receipts.
/// </summary>
/// <remarks>
/// The functions hold no state and are safe from any thread. <see cref="Apply"/> changes the row it
/// is given.
/// </remarks>
internal static class PublicationRowMapper
{
    private const string ClaimTargetProperty = "ClaimTarget";

    /// <summary>
    /// Writes the operation key of a publication the way its row stores it.
    /// </summary>
    /// <param name="operationKey">The caller's replay identity.</param>
    /// <returns>The stored key.</returns>
    internal static string ToKey(Guid operationKey) => operationKey.ToString("D");

    /// <summary>
    /// Writes a first receipt as the row of its operation key.
    /// </summary>
    /// <param name="receipt">The receipt of the claimed publication.</param>
    /// <param name="fingerprint">The 32-byte fingerprint of the publication intent.</param>
    /// <param name="target">The destination at the time of the claim.</param>
    /// <returns>A new row.</returns>
    internal static FindingCommentPublicationRow ToRow(FindingCommentReceipt receipt, ReadOnlyMemory<byte> fingerprint,
        PullRequestLocatorDto target) => new()
        {
            OperationKey = ToKey(receipt.OperationKey),
            FindingId = receipt.FindingId,
            RequestFingerprint = fingerprint.ToArray(),
            Status = receipt.Status,
            ReceiptJson = WithClaimTarget(StoredDocuments.Write(receipt), target)
        };

    /// <summary>
    /// Replaces the outcome a row holds with a newer receipt.
    /// </summary>
    /// <param name="receipt">The newer receipt of the same operation key.</param>
    /// <param name="row">The row to update.</param>
    /// <param name="target">The claimed destination while the provider receipt has no comment reference.</param>
    internal static void Apply(FindingCommentReceipt receipt, FindingCommentPublicationRow row, PullRequestLocatorDto? target)
    {
        row.Status = receipt.Status;
        string json = StoredDocuments.Write(receipt);
        row.ReceiptJson = target is null ? json : WithClaimTarget(json, target);
    }

    /// <summary>
    /// Reads the claim's original destination when it has no acknowledged comment reference.
    /// </summary>
    internal static PullRequestLocatorDto? ClaimTarget(FindingCommentPublicationRow row)
    {
        using var document = JsonDocument.Parse(row.ReceiptJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("A stored comment receipt must be an object.");
        }

        return document.RootElement.TryGetProperty(ClaimTargetProperty, out JsonElement target)
            ? StoredDocuments.Read<PullRequestLocatorDto>(target.GetRawText())
            : null;
    }

    /// <summary>
    /// Freezes the destination of a legacy claim before its pull request observation changes owner.
    /// </summary>
    internal static void PreserveClaimTarget(FindingCommentPublicationRow row, PullRequestLocatorDto target)
    {
        if (ClaimTarget(row) is null)
        {
            row.ReceiptJson = WithClaimTarget(row.ReceiptJson, target);
        }
    }

    private static string WithClaimTarget(string json, PullRequestLocatorDto target)
    {
        JsonObject document = JsonNode.Parse(json)!.AsObject();
        document[ClaimTargetProperty] = JsonNode.Parse(StoredDocuments.Write(target));
        return document.ToJsonString();
    }

    /// <summary>
    /// Reads the receipt a row holds.
    /// </summary>
    /// <param name="row">The stored publication.</param>
    /// <returns>The receipt as it was last written.</returns>
    /// <exception cref="InvalidDataException">The stored receipt breaks a rule of its type.</exception>
    /// <exception cref="System.Text.Json.JsonException">The stored receipt is not JSON of the expected shape.</exception>
    internal static FindingCommentReceipt ToReceipt(FindingCommentPublicationRow row) =>
        StoredDocuments.Read<FindingCommentReceipt>(row.ReceiptJson);
}
