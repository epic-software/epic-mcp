using Epic.Reviews;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Publishes this owner mapping to deployment tooling without loading another module model.
/// </summary>
public static class ReviewsDataModel
{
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
        model.ApplyConfiguration(new FlagDisplayNumberConfiguration());
    }
}
