using Epic.Labs.Findings.Domain;
using Epic.Labs.Findings.Domain.Base;
using Epic.Labs.Findings.Domain.Flag;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Reconstructs split timestamps and verifies immutable evidence before returning it to a caller.
/// </summary>
internal sealed class ReviewMaterialization : IMaterializationInterceptor
{
    /// <inheritdoc/>
    public object InitializedInstance(MaterializationInterceptionData data, object entity)
    {
        if (entity is ConcernContentRevision revision)
        {
            try
            {
                var restored = new ConcernContentRevision(revision.Reference, revision.SchemaVersion, revision.Content,
                    data.GetPropertyValue<byte[]>("reportBytes"), revision.BlockMetadata);
                if (restored.Digest != revision.Digest || revision.Reference.RevisionId.Value != data.GetPropertyValue<string>("RevisionId")
                    || revision.Reference.Scope.RepositoryKey.Value != data.GetPropertyValue<string>("RepositoryKey"))
                    throw new InvalidDataException("Stored revision digest differs from retained evidence.");
                return restored;
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException("Stored revision violates the evidence contract.", error);
            }
        }
        if (entity is Finding) { Offset(data, entity, "CreatedAt", "CreatedOffsetMinutes"); Offset(data, entity, "UpdatedAt", "UpdatedOffsetMinutes"); }
        if (entity is Flag) Offset(data, entity, "RaisedAt", "RaisedOffsetMinutes");
        if (entity is FlagDecision) Offset(data, entity, "DecidedAt", "DecidedOffsetMinutes");
        return entity;
    }

    private static void Offset(MaterializationInterceptionData data, object entity, string property, string offset)
    {
        var value = data.GetPropertyValue<DateTimeOffset>(property).ToOffset(TimeSpan.FromMinutes(data.GetPropertyValue<short>(offset)));
        data.EntityType.FindProperty(property)!.FieldInfo!.SetValue(entity, value);
    }
}
