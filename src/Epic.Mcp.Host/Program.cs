using Epic.Mcp.Host;

return await ModuleHost.RunAsync(args, () =>
{
    if (Environment.GetEnvironmentVariable("MCP_MODULE_ROOT") is not null)
    {
        throw new ModuleException("MOD003", "MCP_MODULE_ROOT is no longer supported. Install the complete release and select features with MCP_MODULES.");
    }
    return ModuleComposition.Create(ModuleSelection.Parse(Environment.GetEnvironmentVariable("MCP_MODULES")), ModuleCatalog.Registrations);
});
