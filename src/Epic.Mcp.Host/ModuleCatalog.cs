using System.Security.Cryptography;
using System.Text.Json;
using Epic.Mcp;

namespace Epic.Mcp.Host;

/// <summary>
/// Describes a trusted package before any module code executes.
/// </summary>
/// <param name="Id">Stable lowercase catalog identifier.</param>
/// <param name="ContractApi">Exact required host API version.</param>
/// <param name="EntryAssembly">Fixed catalog-owned DLL filename.</param>
/// <param name="EntryType">Fixed fully qualified entry type.</param>
/// <param name="Requires">Dependencies that must be selected; Workspace is always included.</param>
/// <param name="OptionalIntegrations">Informational integration IDs; their absence does not enable another module.</param>
/// <param name="Files">Relative package path to SHA256 hex digest map; null or empty is rejected.</param>
public sealed record ModuleManifest(string Id, int ContractApi, string EntryAssembly, string EntryType,
    string[] Requires, string[] OptionalIntegrations, Dictionary<string, string>? Files = null);
/// <summary>
/// Carries validated package metadata to the isolated loader.
/// </summary>
/// <param name="Manifest">Validated manifest; callers must not mutate its arrays or inventory.</param>
/// <param name="Directory">Absolute validated module directory.</param>
/// <param name="EntryAssemblyPath">Absolute validated entry assembly path.</param>
public sealed record ModulePlan(ModuleManifest Manifest, string Directory, string EntryAssemblyPath);

/// <summary>
/// Validates only selected packages before their code can execute.
/// </summary>
/// <remarks>
/// Uses filesystem metadata and SHA256 reads synchronously at startup. Hashes detect changed bytes but do not authenticate a replaced manifest. Caller selection must already be parsed.
/// </remarks>
/// <param name="root">Deployment-controlled root containing fixed catalog subdirectories.</param>
public sealed class ModuleCatalog(string root)
{
    private static readonly IReadOnlyDictionary<string, (string Assembly, string Type)> Entries =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            ["domain-driven-design"] = ("Epic.Modules.DomainDrivenDesign.dll", "Epic.Modules.DomainDrivenDesign.DomainDrivenDesignModule"),
            ["workspace-catalog"] = ("Epic.Modules.WorkspaceCatalog.dll", "Epic.Modules.WorkspaceCatalog.WorkspaceCatalogModule"),
            ["reviews"] = ("Epic.Modules.Reviews.dll", "Epic.Modules.Reviews.ReviewsModule"),
            ["index"] = ("Epic.Modules.Index.dll", "Epic.Modules.Index.IndexModule"),
            ["workspace"] = ("Epic.Modules.Workspace.dll", "Epic.Modules.Workspace.WorkspaceModule")
        };

    /// <summary>
    /// Produces deterministic dependency-first plans without loading assemblies.
    /// </summary>
    /// <param name="selected">Unique stable IDs from ModuleSelection.Parse, including mandatory Workspace.</param>
    /// <returns>Selected plans in dependency order, with ordinal ordering between independent modules.</returns>
    /// <exception cref="ModuleException">MOD001, MOD010 through MOD014, or MOD020 identifies catalog, dependency, identity or package validation failure.</exception>
    public IReadOnlyList<ModulePlan> ResolveAndValidate(IReadOnlyList<string> selected)
    {
        var plans = new Dictionary<string, ModulePlan>(StringComparer.Ordinal);
        foreach (var id in selected)
        {
            if (!Entries.TryGetValue(id, out var entry)) throw new ModuleException("MOD001", $"Unknown module '{id}'.");
            var directory = Path.GetFullPath(Path.Combine(root, id));
            try
            {
                RejectLinks(directory);
                var manifestPath = Path.Combine(directory, "module.json");
                RejectLinks(manifestPath);
                var manifest = JsonSerializer.Deserialize<ModuleManifest>(File.ReadAllText(manifestPath), ModuleContract.Json)
                    ?? throw new JsonException("Empty module manifest.");
                if (manifest.Id != id) throw new ModuleException("MOD014", $"Manifest ID mismatch for '{id}'.");
                if (manifest.ContractApi != ModuleContract.ApiVersion) throw new ModuleException("MOD011", $"Contract mismatch for '{id}'.");
                if (manifest.EntryAssembly != entry.Assembly || manifest.EntryType != entry.Type ||
                    manifest.Requires is null || manifest.OptionalIntegrations is null)
                    throw new ModuleException("MOD020", $"Invalid manifest for '{id}'.");
                var assemblyPath = Path.Combine(directory, entry.Assembly);
                if (!File.Exists(assemblyPath)) throw new ModuleException("MOD010", $"Entry assembly missing for '{id}'.");
                RejectLinks(assemblyPath);
                if (new[] { "Epic.Mcp", "Epic.Configuration", "Epic.Workspace.Contracts", "Epic.Reviews.Contracts" }
                    .Any(contract => File.Exists(Path.Combine(directory, contract + ".dll"))))
                    throw new ModuleException("MOD020", $"Private contract copy in '{id}'.");
                VerifyFiles(directory, manifest);
                plans.Add(id, new(manifest, directory, assemblyPath));
            }
            catch (ModuleException) { throw; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
            { throw new ModuleException("MOD020", $"Cannot read package for '{id}'.", error); }
        }
        foreach (var plan in plans.Values)
            foreach (var required in plan.Manifest.Requires)
                if (!plans.ContainsKey(required)) throw new ModuleException("MOD012", $"'{plan.Manifest.Id}' requires explicit selection of '{required}'.");
        var result = new List<ModulePlan>();
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string id)
        {
            if (visited.Contains(id)) return;
            if (!visiting.Add(id)) throw new ModuleException("MOD013", "Module dependency cycle.");
            foreach (var dependency in plans[id].Manifest.Requires.Order(StringComparer.Ordinal)) Visit(dependency);
            visiting.Remove(id);
            visited.Add(id);
            result.Add(plans[id]);
        }
        foreach (var id in selected.Order(StringComparer.Ordinal)) Visit(id);
        return result;
    }

    private static void VerifyFiles(string directory, ModuleManifest manifest)
    {
        if (manifest.Files is null || manifest.Files.Count == 0)
            throw new ModuleException("MOD020", $"Package hashes missing for '{manifest.Id}'.");
        foreach (var (relative, hash) in manifest.Files)
        {
            var path = Path.GetFullPath(Path.Combine(directory, relative));
            if (!path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ModuleException("MOD020", "Package path escapes module directory.");
            RejectLinks(path);
            if (!File.Exists(path) || !Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).Equals(hash, StringComparison.OrdinalIgnoreCase))
                throw new ModuleException("MOD020", $"Package integrity failure for '{manifest.Id}'.");
        }
        var actual = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
            .Where(path => path != "module.json").Order(StringComparer.Ordinal);
        if (!actual.SequenceEqual(manifest.Files.Keys.Order(StringComparer.Ordinal)))
            throw new ModuleException("MOD020", $"Unlisted package file for '{manifest.Id}'.");
    }

    private static void RejectLinks(string path)
    {
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new ModuleException("MOD020", "Module package paths cannot contain links.");
    }
}
