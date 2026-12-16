using Epic.Infra.Sqlite;
using Epic.Reviews.Data.Sql.Configurations;
using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Publishes the Reviews tables to the Reviews context and to deployment tooling, without loading another module's model.
/// </summary>
public static class ReviewsDataModel
{
    private static readonly ReviewFunctionsInterceptor s_functions = new();

    /// <summary>
    /// Adds what a context needs at run time to use the Reviews mappings.
    /// </summary>
    /// <param name="options">Options of the Reviews context or of a deployment context that contains its tables.</param>
    /// <exception cref="ArgumentNullException">The options are null.</exception>
    /// <remarks>Reuses one stateless interceptor, so operation contexts share EF's service provider cache. Does not open a database.</remarks>
    public static void ConfigureRuntime(DbContextOptionsBuilder options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.AddInterceptors(s_functions);
    }

    /// <summary>
    /// Maps the Reviews tables, keys, relationships and constraints.
    /// </summary>
    /// <param name="model">The model builder of the Reviews context or of the deployment migration model.</param>
    /// <exception cref="ArgumentNullException">The model builder is null.</exception>
    /// <remarks>Configures mappings only. Does not open a database or apply migrations.</remarks>
    public static void Configure(ModelBuilder model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.ApplyConfiguration(new PullRequestConfiguration());
        model.ApplyConfiguration(new WorkspacePullRequestReviewConfiguration());
        model.ApplyConfiguration(new ContentRevisionConfiguration());
        model.ApplyConfiguration(new FindingConfiguration());
        model.ApplyConfiguration(new FindingNoteConfiguration());
        model.ApplyConfiguration(new FindingRegistrationReceiptConfiguration());
        model.ApplyConfiguration(new FlagConfiguration());
        model.ApplyConfiguration(new FlagDecisionConfiguration());
        model.ApplyConfiguration(new FindingDisplayNumberConfiguration());
        model.ApplyConfiguration(new FindingCommentPublicationConfiguration());
        model.ApplyConfiguration(new FindingIssuePublicationConfiguration());
        model.ApplyConfiguration(new FlagDisplayNumberConfiguration());
        SqliteGuidConverter.KeepSuppliedIdentities(model, typeof(ReviewsDataModel).Assembly);
    }

    /// <summary>
    /// Anchors independent review roots to the retained Workspace repository identity.
    /// </summary>
    public static void ConfigureOwnership(ModelBuilder model, ISqliteForeignKeyTarget repository)
    {
        repository.Reference(model.Entity<PullRequestRow>(), row => row.RepositoryId);
        repository.Reference(model.Entity<ContentRevisionRow>(), row => row.RepositoryId);
    }
}
