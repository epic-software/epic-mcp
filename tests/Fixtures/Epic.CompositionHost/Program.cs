using Epic.CompositionHost;
using Epic.Mcp.Host;

return await ModuleHost.RunAsync(args, () =>
{
    ModuleRegistration[] registrations = ModuleCatalog.Registrations.Select(registration =>
        registration.Id is "index" or "reviews"
            ? registration with { Create = () => new ProbeModule(registration.Id) }
            : registration).ToArray();
    return ModuleComposition.Create(ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES")), registrations);
});
