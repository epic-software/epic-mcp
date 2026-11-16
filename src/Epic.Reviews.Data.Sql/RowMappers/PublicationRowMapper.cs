using Epic.Reviews.Contracts;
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
    /// <returns>A new row.</returns>
    internal static FindingCommentPublicationRow ToRow(FindingCommentReceipt receipt, ReadOnlyMemory<byte> fingerprint) => new()
    {
        OperationKey = ToKey(receipt.OperationKey),
        FindingId = receipt.FindingId,
        RequestFingerprint = fingerprint.ToArray(),
        Status = receipt.Status,
        ReceiptJson = StoredDocuments.Write(receipt)
    };

    /// <summary>
    /// Replaces the outcome a row holds with a newer receipt.
    /// </summary>
    /// <param name="receipt">The newer receipt of the same operation key.</param>
    /// <param name="row">The row to update.</param>
    internal static void Apply(FindingCommentReceipt receipt, FindingCommentPublicationRow row)
    {
        row.Status = receipt.Status;
        row.ReceiptJson = StoredDocuments.Write(receipt);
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
