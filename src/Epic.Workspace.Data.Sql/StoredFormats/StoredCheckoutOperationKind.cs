using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Workspace.Data.Sql.StoredFormats;

/// <summary>
/// Freezes the checkout operation kind names stored in SQLite independently of the domain enum.
/// </summary>
internal sealed class StoredCheckoutOperationKind()
    : ValueConverter<CheckoutOperationKind, string>(value => Write(value), stored => Read(stored))
{
    private const string LinkName = "Link";
    private const string CloneName = "Clone";
    private const string ChangeName = "Change";

    /// <summary>
    /// Limits retained values to the names that can be decoded.
    /// </summary>
    internal const string Constraint = $"Kind IN ('{LinkName}', '{CloneName}', '{ChangeName}')";

    /// <summary>
    /// Writes the frozen name of an admitted value.
    /// </summary>
    internal static string Write(CheckoutOperationKind value) => value switch
    {
        CheckoutOperationKind.Link => LinkName,
        CheckoutOperationKind.Clone => CloneName,
        CheckoutOperationKind.Change => ChangeName,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "The checkout operation kind has no stored name.")
    };

    /// <summary>
    /// Reads an exact stored name, with unknown names treated as damaged data.
    /// </summary>
    internal static CheckoutOperationKind Read(string stored) => stored switch
    {
        LinkName => CheckoutOperationKind.Link,
        CloneName => CheckoutOperationKind.Clone,
        ChangeName => CheckoutOperationKind.Change,
        _ => throw new InvalidDataException("A SQLite row has an invalid checkout operation kind.")
    };
}
