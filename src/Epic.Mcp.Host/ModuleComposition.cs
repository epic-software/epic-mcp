using Epic.Mcp;

namespace Epic.Mcp.Host;

/// <summary>
/// Keeps the selected instance and its non-collectible context alive for the host lifetime.
/// </summary>
/// <param name="Plan">Validated package plan.</param>
/// <param name="Module">Entry instance whose identifier matches the plan.</param>
/// <param name="Context">Private module context; it is never unloaded.</param>
public sealed record LoadedModule(ModulePlan Plan, IMcpModule Module, ModuleLoadContext Context);

/// <summary>
/// Validates collisions before every service and MCP registration.
/// </summary>
public static class ModuleComposition
{
    /// <summary>
    /// Instantiates validated entries and checks all descriptors before service registration.
    /// </summary>
    /// <param name="plans">Validated plans in dependency order; entry constructors and metadata getters must have no side effects.</param>
    /// <returns>Loaded modules and contexts in plan order.</returns>
    /// <exception cref="ModuleException">MOD014 for runtime identity mismatch, MOD020 for loading/type failures or MOD021 for descriptor conflicts. Loading failures retain their original inner exception.</exception>
    public static IReadOnlyList<LoadedModule> Load(IReadOnlyList<ModulePlan> plans)
    {
        var loaded = new List<LoadedModule>();
        foreach (var plan in plans)
        {
            try
            {
                var context = new ModuleLoadContext(plan.Manifest.Id, plan.EntryAssemblyPath);
                var assembly = context.LoadFromAssemblyPath(plan.EntryAssemblyPath);
                var type = assembly.GetType(plan.Manifest.EntryType, throwOnError: true)!;
                if (Activator.CreateInstance(type) is not IMcpModule module)
                    throw new ModuleException("MOD020", $"Invalid entry type for '{plan.Manifest.Id}'.");
                if (!StringComparer.Ordinal.Equals(module.Id, plan.Manifest.Id))
                    throw new ModuleException("MOD014", $"Runtime ID mismatch for '{plan.Manifest.Id}'.");
                loaded.Add(new(plan, module, context));
            }
            catch (ModuleException) { throw; }
            catch (Exception error) { throw new ModuleException("MOD020", $"Cannot load '{plan.Manifest.Id}'.", error); }
        }
        foreach (var item in loaded)
        {
            if (item.Module is not IMcpAppIntegration integration) continue;
            var appHost = loaded.SingleOrDefault(candidate => candidate.Module.Id == integration.AppHostModuleId)?.Module;
            if (appHost is IMcpAppHost app)
                integration.AttachToApp(app.AppResourceUri);
        }
        ValidateFeatures(loaded.Select(item => item.Module));
        return loaded;
    }

    /// <summary>
    /// Rejects invalid primitives and capability collisions before lifecycle execution.
    /// </summary>
    /// <param name="modules">Selected metadata providers; no lifecycle method is called.</param>
    /// <exception cref="ModuleException">MOD021 for an unknown kind, blank primitive name, duplicate kind/name, duplicate action or missing feature association.</exception>
    public static void ValidateFeatures(IEnumerable<IMcpModule> modules)
    {
        var features = new HashSet<(string, string)>();
        var actions = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in modules)
        {
            foreach (var feature in module.Features)
                if (feature.Kind is not ("tool" or "resource" or "prompt") || string.IsNullOrWhiteSpace(feature.Name) ||
                    !features.Add((feature.Kind, feature.Name)))
                    throw new ModuleException("MOD021", "Invalid or duplicate MCP primitive.");
            foreach (var capability in module.Capabilities)
                if (!actions.Add(capability.Action) || !module.Features.Any(feature => feature.Name == capability.FeatureName))
                    throw new ModuleException("MOD021", "Invalid or duplicate UI capability.");
        }
    }
}
