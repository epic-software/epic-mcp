using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Microsoft.EntityFrameworkCore.Diagnostics;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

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
                    || revision.Reference.Scope.RepositoryKey.Value != data.GetPropertyValue<string>("RepositoryKey")
                    || restored.Content.Title != data.GetPropertyValue<string>("Title")
                    || restored.Content.ShortDescription != data.GetPropertyValue<string>("ShortDescription")
                    || restored.Content.Severity.Value != data.GetPropertyValue<string>("Severity"))
                {
                    throw new InvalidDataException("Stored revision differs from retained evidence.");
                }

                return restored;
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException("Stored revision violates the evidence contract.", error);
            }
        }
        if (entity is DomainFinding) { Offset(data, entity, "CreatedAt", "CreatedOffsetMinutes"); Offset(data, entity, "UpdatedAt", "UpdatedOffsetMinutes"); }
        if (entity is Flag)
        {
            Offset(data, entity, "RaisedAt", "RaisedOffsetMinutes");
        }

        if (entity is FlagDecision)
        {
            Offset(data, entity, "DecidedAt", "DecidedOffsetMinutes");
        }

        return entity;
    }

    private static void Offset(MaterializationInterceptionData data, object entity, string property, string offset)
    {
        DateTimeOffset value = data.GetPropertyValue<DateTimeOffset>(property).ToOffset(TimeSpan.FromMinutes(data.GetPropertyValue<short>(offset)));
        data.EntityType.FindProperty(property)!.FieldInfo!.SetValue(entity, value);
    }
}
