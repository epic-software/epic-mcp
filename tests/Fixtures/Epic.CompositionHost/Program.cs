using Epic.CompositionHost;
using Epic.Infra.Sqlite;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;

return await ModuleHost.RunAsync(args, () =>
{
    // This program is an entry point as the product's own is: it reads the database path once and hands it on.
    IReadOnlyList<ModuleRegistration> catalog = ModuleCatalog.Registrations(
        EpicDatabase.ResolvePath(Environment.GetEnvironmentVariable(EpicDatabase.PathVariable)));
    if (Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "hosted-flag-source")
    {
        return
        [
            .. ModuleComposition.Create(ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES")), catalog),
            new HostedFlagSourceModule()
        ];
    }

    ModuleRegistration[] registrations = catalog.Select(registration =>
        registration.Id is "index" or "reviews"
            ? registration with { Create = () => new ProbeModule(registration.Id) }
            : registration).ToArray();
    return ModuleComposition.Create(ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES")), registrations);
});
