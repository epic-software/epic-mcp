using System.IO.Pipelines;
using System.Text.Json;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Checks the tools of one module or of a composition, as a client lists them, against the surface every tool must declare.
/// </summary>
/// <remarks>
/// Each module has one small test class in its own file that calls <see cref="ProblemsAsync"/> with the module and
/// asserts that the answer is empty; <c>CompositionToolSurfaceTests</c> checks every module composed as the host
/// composes them. The tools are listed over the wire by a client that declares MCP Apps support, so tools declared
/// for the app view alone are checked too.
/// </remarks>
internal static class ToolSurface
{
    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    /// <summary>
    /// The tools that return text only, because only a model reads them. Such a tool has one form of result and
    /// declares no output schema, so that no client hands a model another form than the one the tool wrote.
    /// </summary>
    internal static readonly IReadOnlySet<string> TextOnly = new HashSet<string>(StringComparer.Ordinal)
    {
        "index_change", "index_read", "index_fetch", "index_publish_preview", "index_publish", "designer_change"
    };

    /// <summary>
    /// The tools of the view that work on this PC and on the host in one call. An installation without a host lists
    /// them and refuses them, so a test that calls the tools of a standalone installation has no result of theirs.
    /// <c>IndexLocalCopyToolTests</c> holds their results against the declared schemas.
    /// </summary>
    internal static readonly IReadOnlySet<string> NeedAHost = new HashSet<string>(StringComparer.Ordinal)
    {
        "index_local_copy_compare", "index_local_copy_fetch", "index_local_copy_publish"
    };

    /// <summary>
    /// Lists what one module's tools lack, including a difference between the tools it declares and the tools it lists.
    /// </summary>
    /// <param name="module">
    /// The module as the host would configure it. A module that contributes tools to another module's app is
    /// attached to that app before the call, as the host does.
    /// </param>
    /// <param name="configure">
    /// Registers the services the module's tools take as method parameters; null runs the module's own
    /// <see cref="IMcpModule.ConfigureServices"/>. Listing never creates a tool class, so services a tool takes
    /// through its constructor need no registration.
    /// </param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>One sentence per problem, ordered by tool name; empty when the surface is complete.</returns>
    internal static async Task<IReadOnlyList<string>> ProblemsAsync(IMcpModule module, Action<IServiceCollection>? configure = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Tool> tools = await ListAsync(module, configure, cancellationToken);
        string[] declared = [.. module.Features.Where(feature => feature.Kind == "tool").Select(feature => feature.Name)];
        string[] listed = [.. tools.Select(tool => tool.Name)];
        return
        [
            .. declared.Except(listed, StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(name => $"{name}: declared by the module but not listed."),
            .. listed.Except(declared, StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(name => $"{name}: listed but not declared by the module."),
            .. Problems(tools)
        ];
    }

    /// <summary>
    /// Lists one module's tools over the wire as a client with MCP Apps support sees them.
    /// </summary>
    /// <param name="module">The module whose tools are registered.</param>
    /// <param name="configure">Service registrations; null runs the module's own <see cref="IMcpModule.ConfigureServices"/>.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The tools in the order the server lists them.</returns>
    internal static Task<IReadOnlyList<Tool>> ListAsync(IMcpModule module, Action<IServiceCollection>? configure = null,
        CancellationToken cancellationToken = default) =>
        ListAsync(services => services.AddMcpServer().WithToolBoundary(), [module], configure, apps: true, cancellationToken);

    /// <summary>
    /// Lists the tools of a composition of modules over the wire, with the server the host configures.
    /// </summary>
    /// <param name="modules">
    /// The modules in the order the host configures them, each attached to the app it contributes to, as
    /// <see cref="ModuleComposition.Create"/> returns them. Each module registers its own services.
    /// </param>
    /// <param name="apps">True to list as a client that declares MCP Apps support; false to list as a client that declares no capabilities.</param>
    /// <param name="cancellationToken">Cancels the listing.</param>
    /// <returns>The tools in the order the server lists them.</returns>
    internal static Task<IReadOnlyList<Tool>> ListAsync(IReadOnlyList<IMcpModule> modules, bool apps, CancellationToken cancellationToken = default) =>
        ListAsync(services => services.AddEpicServer(), modules, configure: null, apps, cancellationToken);

    private static async Task<IReadOnlyList<Tool>> ListAsync(Func<IServiceCollection, IMcpServerBuilder> server, IReadOnlyList<IMcpModule> modules,
        Action<IServiceCollection>? configure, bool apps, CancellationToken cancellationToken)
    {
        var input = new Pipe();
        var output = new Pipe();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        IMcpServerBuilder mcp = server(builder.Services).WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream());
        foreach (IMcpModule module in modules)
        {
            (configure ?? module.ConfigureServices)(builder.Services);
            module.ConfigureMcp(mcp);
        }

        using IHost host = builder.Build();
        await host.StartAsync(cancellationToken);
        try
        {
            await using McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                new McpClientOptions { Capabilities = apps ? s_apps : null }, cancellationToken: cancellationToken);
            IList<McpClientTool> tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
            return [.. tools.Select(tool => tool.ProtocolTool)];
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// Lists what the given tools lack: a title, a description, a description on a parameter, an explicit
    /// read-only, destructive or open-world annotation, or an output schema. A tool in <see cref="TextOnly"/> lacks
    /// nothing without an output schema, and may not declare one.
    /// </summary>
    /// <remarks>
    /// A member of an object parameter, at any depth and inside a list, counts as a parameter and is named by
    /// its path, such as <c>request.title</c> or <c>items[].name</c>.
    /// </remarks>
    /// <param name="tools">Tools as a client lists them.</param>
    /// <returns>One sentence per problem, ordered by tool name and then in the order above; empty when nothing lacks.</returns>
    internal static IReadOnlyList<string> Problems(IEnumerable<Tool> tools)
    {
        var problems = new List<string>();
        foreach (Tool tool in tools.OrderBy(tool => tool.Name, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(tool.Title))
            {
                problems.Add($"{tool.Name}: no title.");
            }

            if (string.IsNullOrWhiteSpace(tool.Description))
            {
                problems.Add($"{tool.Name}: no description.");
            }

            if (tool.InputSchema.ValueKind == JsonValueKind.Object && tool.InputSchema.TryGetProperty("properties", out JsonElement parameters)
                && parameters.ValueKind == JsonValueKind.Object)
            {
                problems.AddRange(parameters.EnumerateObject().SelectMany(parameter => Undescribed(parameter.Name, parameter.Value))
                    .Select(path => $"{tool.Name}: parameter '{path}' has no description."));
            }

            if (tool.Annotations?.ReadOnlyHint is null)
            {
                problems.Add($"{tool.Name}: readOnlyHint is not set.");
            }

            if (tool.Annotations?.DestructiveHint is null)
            {
                problems.Add($"{tool.Name}: destructiveHint is not set.");
            }

            if (tool.Annotations?.OpenWorldHint is null)
            {
                problems.Add($"{tool.Name}: openWorldHint is not set.");
            }

            if (TextOnly.Contains(tool.Name))
            {
                if (tool.OutputSchema is not null)
                {
                    problems.Add($"{tool.Name}: declares an output schema, but returns text only.");
                }
            }
            else if (tool.OutputSchema is null)
            {
                problems.Add($"{tool.Name}: no output schema.");
            }
        }

        return problems;
    }

    /// <summary>
    /// Lists where a successful result differs from the output schema its tool declares.
    /// </summary>
    /// <remarks>
    /// The check reads the schema rules the SDK generates from a result record: types, members, required members,
    /// list items, listed values, alternatives and local references. A member the schema does not declare is a
    /// problem too, because the declared record is the contract a client relies on.
    /// </remarks>
    /// <param name="tool">The tool as a client lists it.</param>
    /// <param name="result">A successful result of that tool.</param>
    /// <returns>One sentence per difference, each naming the place in the result; empty when the result has the declared shape.</returns>
    internal static IReadOnlyList<string> ResultProblems(Tool tool, CallToolResult result)
    {
        var problems = new List<string>();
        if (tool.OutputSchema is not { } schema)
        {
            problems.Add($"{tool.Name}: no output schema.");
        }
        else if (result.IsError == true)
        {
            problems.Add($"{tool.Name}: the result is an error.");
        }
        else if (result.StructuredContent is not { } content)
        {
            problems.Add($"{tool.Name}: the result has no structured content.");
        }
        else
        {
            Compare(schema, schema, content, "$", problems);
        }

        return problems;
    }

    private static bool HasDescription(JsonElement schema) =>
        schema.ValueKind == JsonValueKind.Object && schema.TryGetProperty("description", out JsonElement description)
        && description.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(description.GetString());

    // A model reads the members of an object parameter as it reads the parameter, so each of them needs its own text.
    private static IEnumerable<string> Undescribed(string path, JsonElement schema)
    {
        if (!HasDescription(schema))
        {
            yield return path;
        }

        foreach (string member in UndescribedMembers(path, schema))
        {
            yield return member;
        }
    }

    private static IEnumerable<string> UndescribedMembers(string path, JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            yield break;
        }

        if (schema.TryGetProperty("properties", out JsonElement members) && members.ValueKind == JsonValueKind.Object)
        {
            foreach (string member in members.EnumerateObject().SelectMany(member => Undescribed($"{path}.{member.Name}", member.Value)))
            {
                yield return member;
            }
        }

        if (schema.TryGetProperty("items", out JsonElement items))
        {
            // The list has the text; an item needs none of its own, its members do.
            foreach (string member in UndescribedMembers(path + "[]", items))
            {
                yield return member;
            }
        }
    }

    private static void Compare(JsonElement root, JsonElement schema, JsonElement value, string path, List<string> problems)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            // A schema of true accepts every value.
            return;
        }

        if (schema.TryGetProperty("$ref", out JsonElement reference) && reference.GetString() is { } pointer)
        {
            Compare(root, Resolve(root, pointer), value, path, problems);
            return;
        }

        if (schema.TryGetProperty("anyOf", out JsonElement alternatives) && alternatives.ValueKind == JsonValueKind.Array)
        {
            bool matches = alternatives.EnumerateArray().Any(alternative =>
            {
                var found = new List<string>();
                Compare(root, alternative, value, path, found);
                return found.Count == 0;
            });
            if (!matches)
            {
                problems.Add($"{path}: matches none of the declared alternatives.");
            }

            return;
        }

        if (schema.TryGetProperty("type", out JsonElement type))
        {
            string[] types = type.ValueKind == JsonValueKind.Array
                ? [.. type.EnumerateArray().Select(entry => entry.GetString()!)]
                : [type.GetString()!];
            if (!types.Any(name => IsType(name, value)))
            {
                problems.Add($"{path}: must be {string.Join(" or ", types)}, but is {Kind(value)}.");
                return;
            }
        }

        if (schema.TryGetProperty("enum", out JsonElement choices) && !choices.EnumerateArray().Any(choice => JsonElement.DeepEquals(choice, value)))
        {
            problems.Add($"{path}: is not one of the declared values.");
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            CompareMembers(root, schema, value, path, problems);
        }
        else if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement items))
        {
            int index = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                Compare(root, items, item, $"{path}[{index++}]", problems);
            }
        }
    }

    private static void CompareMembers(JsonElement root, JsonElement schema, JsonElement value, string path, List<string> problems)
    {
        bool hasMembers = schema.TryGetProperty("properties", out JsonElement members) && members.ValueKind == JsonValueKind.Object;
        bool hasOthers = schema.TryGetProperty("additionalProperties", out JsonElement others);
        if (schema.TryGetProperty("required", out JsonElement required))
        {
            problems.AddRange(required.EnumerateArray().Select(entry => entry.GetString()!)
                .Where(name => !value.TryGetProperty(name, out _)).Select(name => $"{path}.{name}: is required but missing."));
        }

        foreach (JsonProperty member in value.EnumerateObject())
        {
            if (hasMembers && members.TryGetProperty(member.Name, out JsonElement memberSchema))
            {
                Compare(root, memberSchema, member.Value, $"{path}.{member.Name}", problems);
            }
            else if (hasOthers)
            {
                Compare(root, others, member.Value, $"{path}.{member.Name}", problems);
            }
            else if (hasMembers)
            {
                problems.Add($"{path}.{member.Name}: is not declared in the output schema.");
            }
        }
    }

    private static JsonElement Resolve(JsonElement root, string pointer)
    {
        JsonElement current = root;
        foreach (string segment in pointer.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            string name = segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            current = current.ValueKind == JsonValueKind.Array ? current[int.Parse(name, System.Globalization.CultureInfo.InvariantCulture)] : current.GetProperty(name);
        }

        return current;
    }

    private static bool IsType(string type, JsonElement value) => type switch
    {
        "string" => value.ValueKind == JsonValueKind.String,
        "integer" => value.ValueKind == JsonValueKind.Number && (value.TryGetInt64(out _) || value.TryGetUInt64(out _)),
        "number" => value.ValueKind == JsonValueKind.Number,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => true
    };

    private static string Kind(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => "a string",
        JsonValueKind.Number => "a number",
        JsonValueKind.True or JsonValueKind.False => "a boolean",
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "a list",
        _ => "null"
    };
}
