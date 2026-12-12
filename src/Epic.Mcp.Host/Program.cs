using Epic.Mcp.Host;
using Epic.Mcp.Hosting;

return await ModuleHost.RunAsync(args, () =>
{
    if (Environment.GetEnvironmentVariable("MCP_MODULE_ROOT") is not null)
    {
        throw new ModuleException("MOD003", "MCP_MODULE_ROOT is no longer supported. Install the complete release and select features with MCP_MODULES.");
    }
    var configuration = Environment.GetEnvironmentVariable("MCP_MODULES");
    IReadOnlyList<string> backend = ModuleSelection.Parse(configuration, out IReadOnlyList<string> requested);

    // Reviews is part of the Workspace UI, including in the existing installer profile.
    string[] enabled = configuration is null ? ["workspace"] : requested
        .Select(id => id == "reviews" ? "workspace" : id)
        .Where(id => id is "workspace" or "index" or "designer")
        .Distinct(StringComparer.Ordinal)
        .ToArray();
    var defaultModule = Environment.GetEnvironmentVariable("MCP_DEFAULT_MODULE")?.Trim();
    return ModuleComposition.Create(backend, ModuleCatalog.ForApp(enabled, defaultModule, HostedMode.Read(Environment.GetEnvironmentVariable)));
});
