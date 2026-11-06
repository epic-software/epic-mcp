using Epic.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql.Configuration;

/// <summary>
/// Persists the actual settings aggregate and bounds installation-wide configuration.
/// </summary>
internal sealed class SettingsConfiguration : IEntityTypeConfiguration<Settings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Settings> builder)
    {
        builder.ToTable("Settings", table =>
        {
            table.HasCheckConstraint("CK_Settings_Singleton", "Id = 1");
            table.HasCheckConstraint("CK_Settings_CommentWritingStyleLength", "length(AzureDevOpsCommentWritingStyle) <= 1000");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.AzureDevOpsOrganizationUrl).HasConversion(value => value!.AbsoluteUri, value => new Uri(value, UriKind.Absolute));
        builder.Property(x => x.AzureDevOpsCommentWritingStyle).HasMaxLength(Settings.MaximumCommentWritingStyleLength).IsRequired();
        builder.HasData(new Settings());
    }
}
