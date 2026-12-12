using Epic.CompositionHost;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;

return await ModuleHost.RunAsync(args, () =>
{
    if (Environment.GetEnvironmentVariable("EPIC_FIXTURE") == "hosted-flag-source")
    {
        return
        [
            .. ModuleComposition.Create(ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES")), ModuleCatalog.Registrations),
            new HostedFlagSourceModule()
        ];
    }

    ModuleRegistration[] registrations = ModuleCatalog.Registrations.Select(registration =>
        registration.Id is "index" or "reviews"
            ? registration with { Create = () => new ProbeModule(registration.Id) }
            : registration).ToArray();
    return ModuleComposition.Create(ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES")), registrations);
});
