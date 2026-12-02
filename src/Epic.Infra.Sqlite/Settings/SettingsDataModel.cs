using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sqlite;

/// <summary>Keeps settings storage independent of contributing modules and connectors.</summary>
public static class SettingsDataModel
{
    /// <summary>Enforces owner identity and valid JSON while validation stays with its owner.</summary>
    public static void Configure(ModelBuilder model)
    {
        model.Entity<ConfigurationSpecRow>(row =>
        {
            row.ToTable("ConfigurationSpecs", table => table.HasCheckConstraint("CK_ConfigurationSpecs_Json", "json_valid(Json) AND json_extract(Json, '$.id') IS OwnerId"));
            row.HasKey(value => value.OwnerId);
            row.Property(value => value.Json).IsRequired();
        });
        model.Entity<SettingsDocumentRow>(row =>
        {
            row.ToTable("SettingsDocuments", table => table.HasCheckConstraint("CK_SettingsDocuments_Json", "json_valid(Json)"));
            row.HasKey(value => value.OwnerId);
            row.Property(value => value.Json).IsRequired();
        });
    }
}
