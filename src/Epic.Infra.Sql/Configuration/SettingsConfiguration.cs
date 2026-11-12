using Epic.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql.Configuration;

/// <summary>
/// Keeps provider preferences on the existing installation settings schema.
/// </summary>
internal sealed class SettingsConfiguration : IEntityTypeConfiguration<AzureDevOpsSettings>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<AzureDevOpsSettings> builder)
    {
        builder.ToTable("Settings", table =>
        {
            table.HasCheckConstraint("CK_Settings_Singleton", "Id = 1");
            table.HasCheckConstraint("CK_Settings_CommentWritingStyleLength", "length(AzureDevOpsCommentWritingStyle) <= 1000");
        });
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.AzureDevOpsOrganizationUrl).HasConversion(value => value!.AbsoluteUri, value => new Uri(value, UriKind.Absolute));
        builder.Property(x => x.AzureDevOpsCommentWritingStyle).HasMaxLength(AzureDevOpsSettings.MaximumCommentWritingStyleLength).IsRequired();
        builder.HasData(new AzureDevOpsSettings());
    }
}
