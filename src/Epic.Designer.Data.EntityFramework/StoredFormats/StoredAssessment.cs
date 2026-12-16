using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Designer.Data.EntityFramework.StoredFormats;

/// <summary>
/// Freezes the assessment names stored in SQLite independently of the domain enum.
/// </summary>
internal sealed class StoredAssessment() : ValueConverter<Assessment, string>(value => Write(value), stored => Read(stored))
{
    private const string ImplementedName = "Implemented";
    private const string PartialName = "Partial";
    private const string NoImplementationFoundName = "NoImplementationFound";

    /// <summary>
    /// Limits retained values to the names that can be decoded.
    /// </summary>
    internal const string Constraint = $"Assessment IN ('{ImplementedName}','{PartialName}','{NoImplementationFoundName}')";

    /// <summary>
    /// Writes the frozen name of an admitted value.
    /// </summary>
    internal static string Write(Assessment value) => value switch
    {
        Assessment.Implemented => ImplementedName,
        Assessment.Partial => PartialName,
        Assessment.NoImplementationFound => NoImplementationFoundName,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "The assessment has no stored name.")
    };

    /// <summary>
    /// Reads an exact stored name, with unknown names treated as damaged data.
    /// </summary>
    internal static Assessment Read(string stored) => stored switch
    {
        ImplementedName => Assessment.Implemented,
        PartialName => Assessment.Partial,
        NoImplementationFoundName => Assessment.NoImplementationFound,
        _ => throw new InvalidDataException("A SQLite row has an invalid assessment.")
    };
}
