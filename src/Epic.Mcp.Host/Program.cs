using Epic.Mcp.Host;

if (args is ["--epic-cli", ..])
{
    args = args[1..];
    if (args is not ["dashboard"])
    {
        Console.WriteLine("Usage: epic dashboard");
        return args is [] or ["--help" or "-h"] or ["dashboard", "--help" or "-h"] ? 0 : 2;
    }
}

bool dashboard = args is ["dashboard"];
return await ModuleHost.RunAsync(dashboard ? [] : args, () =>
{
    if (Environment.GetEnvironmentVariable("MCP_MODULE_ROOT") is not null)
    {
        throw new ModuleException("MOD003", "MCP_MODULE_ROOT is no longer supported. Install the complete release and select features with MCP_MODULES.");
    }
    if (dashboard && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EPIC_DATABASE")))
    {
        string directory = AppContext.BaseDirectory;
        string record = Path.Combine(directory, "DATABASE");
        if (File.Exists(Path.Combine(directory, "VERSION")))
        {
            Environment.SetEnvironmentVariable("EPIC_DATABASE", ReadInstalledDatabase(record));
        }
        else if (File.Exists(record))
        {
            Environment.SetEnvironmentVariable("EPIC_DATABASE", File.ReadAllText(record).TrimEnd('\r', '\n'));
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

static string ReadInstalledDatabase(string record)
{
    const string recovery = "Restore the installation's DATABASE file and database, or set EPIC_DATABASE to the absolute database path.";
    try
    {
        if (File.ReadAllLines(record) is [string path] && Path.IsPathFullyQualified(path) && File.Exists(path))
        {
            return path;
        }
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        throw new ModuleException("MOD020", recovery, error);
    }
    throw new ModuleException("MOD020", recovery);
}
