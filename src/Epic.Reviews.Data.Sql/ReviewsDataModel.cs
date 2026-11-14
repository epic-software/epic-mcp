using Epic.Reviews;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Publishes this owner mapping to deployment tooling without loading another module model.
/// </summary>
public static class ReviewsDataModel
{
    private static readonly ReviewMaterialization s_materialization = new();

    /// <summary>
    /// Shares evidence validation with the deployment model without exposing materialization helpers.
    /// </summary>
    /// <param name="options">Options for an owner or deployment context containing Reviews mappings.</param>
    /// <remarks>Reuses one stateless interceptor so operation contexts share EF service-provider caching. Does not open a database.</remarks>
    public static void ConfigureRuntime(DbContextOptionsBuilder options) => options.AddInterceptors(s_materialization);

    /// <summary>
    /// Preserves review offsets and immutable evidence columns before a deployment context saves.
    /// </summary>
    /// <param name="context">The caller-owned context. Access must be serialized until saving completes.</param>
    public static void PrepareChanges(DbContext context) => ReviewsChangeTracking.PrepareChanges(context);

    /// <summary>
    /// Applies only this owner tables and relationships.
    /// </summary>
    /// <param name="model">The model builder used by the Reviews context or deployment migration model.</param>
    /// <remarks>Configures mappings only. Does not open a database or apply migrations.</remarks>
    public static void Configure(ModelBuilder model)
    {
        model.ApplyConfiguration(new PullRequestConfiguration());
        model.ApplyConfiguration(new WorkspacePullRequestReviewConfiguration());
        model.ApplyConfiguration(new RevisionConfiguration());
        model.ApplyConfiguration(new FindingConfiguration());
        model.ApplyConfiguration(new NoteConfiguration());
        model.ApplyConfiguration(new RegistrationReceiptConfiguration());
        model.ApplyConfiguration(new FlagConfiguration());
        model.ApplyConfiguration(new FlagDecisionConfiguration());
        model.ApplyConfiguration(new FindingDisplayNumberConfiguration());
        model.ApplyConfiguration(new FindingCommentPublicationConfiguration());
        model.ApplyConfiguration(new FlagDisplayNumberConfiguration());
    }
}
