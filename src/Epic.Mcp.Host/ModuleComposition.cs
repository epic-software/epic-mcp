using Epic.Mcp;

namespace Epic.Mcp.Host;

/// <summary>
/// Rejects incomplete selections and descriptor collisions before service registration.
/// </summary>
public static class ModuleComposition
{
    /// <summary>
    /// Constructs selected modules in the release's declared dependency order.
    /// </summary>
    /// <param name="selection">Validated selection syntax, including mandatory Workspace.</param>
    /// <param name="registrations">Built-in registrations or test-owned factories.</param>
    /// <returns>Only selected module instances, ready for registration.</returns>
    public static IReadOnlyList<IMcpModule> Create(IReadOnlyList<string> selection, IReadOnlyList<ModuleRegistration> registrations)
    {
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (ModuleRegistration registration in registrations)
        {
            if (registration.Requires.Any(dependency => !known.Contains(dependency)) || !known.Add(registration.Id))
            {
                throw new ModuleException("MOD013", "Built-in modules must have unique IDs and dependencies must precede consumers.");
            }
        }

        var selected = selection.ToHashSet(StringComparer.Ordinal);
        foreach (string id in selected)
        {
            if (!known.Contains(id))
            {
                throw new ModuleException("MOD001", $"Unknown module '{id}'.");
            }
        }
        foreach (ModuleRegistration registration in registrations.Where(item => selected.Contains(item.Id)))
        {
            foreach (string dependency in registration.Requires)
            {
                if (!selected.Contains(dependency))
                {
                    throw new ModuleException("MOD012", $"'{registration.Id}' requires explicit selection of '{dependency}'.");
                }
            }
        }

        var modules = new List<IMcpModule>();
        foreach (ModuleRegistration registration in registrations.Where(item => selected.Contains(item.Id)))
        {
            try
            {
                IMcpModule module = registration.Create();
                if (module.Id != registration.Id)
                {
                    throw new ModuleException("MOD014", $"Runtime ID mismatch for '{registration.Id}'.");
                }
                modules.Add(module);
            }
            catch (ModuleException)
            {
                throw;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                throw new ModuleException("MOD020", $"Cannot construct '{registration.Id}'.", error);
            }
        }
        foreach (IMcpModule module in modules)
        {
            if (module is IMcpAppIntegration integration
                && modules.SingleOrDefault(candidate => candidate.Id == integration.AppHostModuleId) is IMcpAppHost host)
            {
                integration.AttachToApp(host.AppResourceUri);
            }
        }
        ValidateFeatures(modules);
        return modules;
    }

    /// <summary>
    /// Protects SDK registration and action routing from ambiguous descriptors.
    /// </summary>
    /// <param name="modules">Selected metadata providers; no lifecycle method is called.</param>
    public static void ValidateFeatures(IEnumerable<IMcpModule> modules)
    {
        var features = new HashSet<(string, string)>();
        var actions = new HashSet<string>(StringComparer.Ordinal);
        foreach (IMcpModule module in modules)
        {
            foreach (McpFeature feature in module.Features)
            {
                if (feature.Kind is not ("tool" or "resource" or "prompt") || string.IsNullOrWhiteSpace(feature.Name)
                    || !features.Add((feature.Kind, feature.Name)))
                {
                    throw new ModuleException("MOD021", "Invalid or duplicate MCP primitive.");
                }
            }
            foreach (string action in module.ToolOnlyActions.Concat(module.LoopbackOnlyActions))
            {
                if (string.IsNullOrWhiteSpace(action) || !actions.Add(action))
                {
                    throw new ModuleException("MOD021", "Invalid or duplicate non-dispatched capability.");
                }
            }

            foreach (ModuleCapability capability in module.Capabilities)
            {
                if (string.IsNullOrWhiteSpace(capability.Action) || !actions.Add(capability.Action)
                    || !module.Features.Any(feature => feature.Name == capability.FeatureName))
                {
                    throw new ModuleException("MOD021", "Invalid or duplicate UI capability.");
                }
            }
        }
    }
}
