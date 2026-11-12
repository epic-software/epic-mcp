namespace Epic.Modules.Workspace;

/// <summary>
/// Reads bundled assets independently of the host working directory.
/// </summary>
internal static class WorkspaceAssets
{
    /// <summary>
    /// Loads a named asset from the Workspace module.
    /// </summary>
    internal static string Read(string name)
    {
        using var stream = typeof(WorkspaceAssets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing Workspace asset: {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
