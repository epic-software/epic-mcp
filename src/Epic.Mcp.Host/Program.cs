using Epic.Mcp.Host;

bool dashboard = args is ["dashboard"];
return await ModuleHost.RunAsync(dashboard ? [] : args, () =>
{
    if (Environment.GetEnvironmentVariable("MCP_MODULE_ROOT") is not null)
    {
        throw new ModuleException("MOD003", "MCP_MODULE_ROOT is no longer supported. Install the complete release and select features with MCP_MODULES.");
    }
    if (dashboard && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EPIC_DATABASE")))
    {
        var installedDatabase = Path.Combine(AppContext.BaseDirectory, "DATABASE");
        if (File.Exists(installedDatabase))
        {
            Environment.SetEnvironmentVariable("EPIC_DATABASE", File.ReadAllText(installedDatabase).TrimEnd('\r', '\n'));
        }
    }
    var configuration = Environment.GetEnvironmentVariable("MCP_MODULES")
        ?? (dashboard ? "reviews,index,workspace-catalog" : null);
    IReadOnlyList<string> backend = ModuleSelection.Parse(configuration, out IReadOnlyList<string> requested);

    // Reviews is part of the Workspace UI, including in the existing installer profile.
    string[] enabled = configuration is null ? ["workspace"] : requested
        .Select(id => id == "reviews" ? "workspace" : id)
        .Where(id => id is "workspace" or "index" or "designer")
        .Distinct(StringComparer.Ordinal)
        .ToArray();
    var defaultModule = Environment.GetEnvironmentVariable("MCP_DEFAULT_MODULE")?.Trim();
    return ModuleComposition.Create(backend, ModuleCatalog.ForApp(enabled, defaultModule));
}, dashboard);
