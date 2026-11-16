using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Reviews.Domain;

namespace Epic.Reviews.Data.Sql.StoredFormats.Converters;

/// <summary>
/// Stores the outcome of an execution run as a fixed number.
/// </summary>
/// <remarks>The stored numbers are fixed here, so reordering the enum cannot change what a stored run means.</remarks>
internal sealed class ExecutionOutcomeConverter : JsonConverter<ExecutionOutcome>
{
    /// <inheritdoc/>
    public override ExecutionOutcome Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int stored)
            ? stored switch
            {
                0 => ExecutionOutcome.Reproduced,
                1 => ExecutionOutcome.NotReproduced,
                2 => ExecutionOutcome.Inconclusive,
                3 => ExecutionOutcome.Blocked,
                4 => ExecutionOutcome.NotRun,
                _ => throw new JsonException("Stored execution outcome is not defined.")
            }
            : throw new JsonException("Stored execution outcome is not a number.");

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, ExecutionOutcome value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteNumberValue(value switch
        {
            ExecutionOutcome.Reproduced => 0,
            ExecutionOutcome.NotReproduced => 1,
            ExecutionOutcome.Inconclusive => 2,
            ExecutionOutcome.Blocked => 3,
            ExecutionOutcome.NotRun => 4,
            _ => throw new JsonException("The execution outcome is not defined.")
        });
    }
}
