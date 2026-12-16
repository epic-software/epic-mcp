using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql;
using Epic.Infra.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.Designer.Composition;

/// <summary>
/// Composes the Designer module of an installation on a PC, on its SQLite database.
/// </summary>
public static class LocalDesignerModule
{
    /// <summary>
    /// Creates the module on the database it is given.
    /// </summary>
    /// <param name="databasePath">
    /// The absolute path of the database. The program resolves it once at start: the module reads nothing from the
    /// process and has no default.
    /// </param>
    /// <returns>The module, which checks the database when it is initialized.</returns>
    /// <exception cref="ArgumentException">The database path is null, blank or not absolute.</exception>
    public static DesignerModule Create(string databasePath) =>
        new(new SqliteDesignerStorage(EpicDatabase.RequirePath(databasePath)));

    /// <summary>
    /// Lets the composition root supply the catalogue when no Designer UI has been selected.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <param name="databasePath">The absolute path of the database that keeps the requirements.</param>
    public static void AddCatalogue(IServiceCollection services, string databasePath)
    {
        if (!services.Any(service => service.ServiceType == typeof(IRequirementCatalogue)))
        {
            services.AddRequirementPersistence(databasePath);
            services.AddSingleton<IRequirementCatalogue, DesignerRequirements>();
        }
    }
}
