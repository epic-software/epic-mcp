namespace Epic.Mcp;

/// <summary>
/// Lets another selected module associate its tools with this module's registered MCP App.
/// </summary>
public interface IMcpAppHost
{
    /// <summary>
    /// Supplies the URI of the app resource the host module will register.
    /// </summary>
    string AppResourceUri { get; }
}

/// <summary>
/// Lets a module contribute app primitives only when its selected app host can serve them.
/// </summary>
public interface IMcpAppIntegration
{
    /// <summary>
    /// Identifies the module that owns the app resource.
    /// </summary>
    string AppHostModuleId { get; }

    /// <summary>
    /// Binds the selected app resource before feature validation and registration.
    /// </summary>
    void AttachToApp(string resourceUri);
}
