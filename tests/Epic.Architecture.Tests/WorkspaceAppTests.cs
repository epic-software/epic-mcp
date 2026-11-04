using System.Text.Json;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.Architecture.Tests;

[Trait("Requirement", "workspace-mcp-app")]
public sealed class WorkspaceAppTests
{
    private const string Uri = "ui://epic/workspace/app.html";
    private const string SeedContext = "CTX-PR-REVIEW";
    private static readonly ClientCapabilities Apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    [Fact]
    public async Task PublishedModule_AdvertisesViewAndReturnsTextToClientsWithoutApps()
    {
        await using var server = await ServerProcess.StartAsync("workspace");
        var tools = await server.Client.ListToolsAsync();
        var open = Assert.Single(tools, tool => tool.Name == "workspace_open");
        var ui = open.ProtocolTool.Meta!["ui"]!;
        var entrypoint = Assert.Single(open.ProtocolTool.Meta!["openai/ui"]!["entrypoints"]!.AsArray());
        Assert.Equal("thread", entrypoint!["type"]!.GetValue<string>());
        Assert.Equal(Uri, ui["resourceUri"]!.GetValue<string>());
        Assert.Contains("model", ui["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
        Assert.Contains("app", ui["visibility"]!.AsArray().Select(value => value!.GetValue<string>()));
        foreach (var tool in tools.Where(tool => tool.Name != "workspace_open"))
            Assert.Equal("app", Assert.Single(tool.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray())!.GetValue<string>());

        var launch = await server.Client.CallToolAsync("workspace_open");
        Assert.Equal("Epic Workspace: 1 bounded contexts, 31 concepts and 24 relationships.",
            Assert.IsType<TextContentBlock>(Assert.Single(launch.Content)).Text);
        Assert.Equal(31, launch.StructuredContent!.Value.GetProperty("conceptCount").GetInt32());

        var resource = Assert.Single(await server.Client.ListResourcesAsync(), item => item.Uri == Uri);
        Assert.Equal(Uri, resource.Uri);
        var contents = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(Uri)).Contents));
        Assert.Equal(Uri, contents.Uri);
        Assert.Equal("text/html;profile=mcp-app", contents.MimeType);
        Assert.StartsWith("<!doctype html>", contents.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<div id=\"root\"></div>", contents.Text);
        Assert.DoesNotMatch(new Regex("<(?:script|link)\\b[^>]*(?:src|href)=", RegexOptions.IgnoreCase),
            contents.Text[..contents.Text.IndexOf("<script", StringComparison.Ordinal)] +
            contents.Text[contents.Text.LastIndexOf("</script>", StringComparison.Ordinal)..]);
        Assert.Contains("data:font/woff2;base64,", contents.Text);
        Assert.NotNull(contents.Meta?["ui"]?["csp"]);
        var display = contents.Meta!["openai/ui"]!;
        Assert.Equal("fullscreen", display["preferredDisplayMode"]!.GetValue<string>());
        Assert.Equal(new[] { "inline", "fullscreen" },
            display["availableDisplayModes"]!.AsArray().Select(mode => mode!.GetValue<string>()));
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(contents.Text), 1, 1_100_000);

        const string rendererUri = "epic://workspace/mermaid.js";
        var renderer = Assert.IsType<TextResourceContents>(Assert.Single((await server.Client.ReadResourceAsync(rendererUri)).Contents));
        Assert.Equal("text/javascript", renderer.MimeType);
        Assert.Contains("globalThis[\"mermaid\"]", renderer.Text);
    }

    [Fact]
    public async Task PublishedModule_PersistsScopedEditsAcrossRestartsAndComposesWithFindings()
    {
        var path = Path.Combine(ServerProcess.Repository, "artifacts", "tests", $"workspace-{Guid.NewGuid():N}.db");
        var environment = new Dictionary<string, string?> { ["EPIC_DATABASE"] = path };
        string contextId;
        string rootId;
        string fieldId;
        await using (var server = await ServerProcess.StartAsync("findings,workspace", extra: environment, capabilities: Apps))
        {
            var model = await Call(server, "model_get");
            Assert.Equal(31, model.GetProperty("concepts").GetArrayLength());
            Assert.Equal(24, model.GetProperty("relationships").GetArrayLength());
            Assert.Empty(model.GetProperty("fields").EnumerateArray());
            var workspace = Path.Combine(ServerProcess.Repository, "src", "Epic.Labs.Workspace");
            using var seed = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(workspace, "seed.json")));
            using var definitions = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(workspace, "finding-model.json")));
            var concepts = seed.RootElement.GetProperty("concepts").EnumerateArray()
                .Concat(definitions.RootElement.GetProperty("concepts").EnumerateArray())
                .GroupBy(item => item.GetProperty("id").GetString()).Select(group => group.Last());
            AssertSeed("boundedContexts", seed.RootElement.GetProperty("boundedContexts").EnumerateArray());
            AssertSeed("concepts", concepts);
            AssertSeed("relationships", definitions.RootElement.GetProperty("relationships").EnumerateArray());

            void AssertSeed(string collection, IEnumerable<JsonElement> expected)
            {
                var stored = model.GetProperty(collection).EnumerateArray().ToArray();
                foreach (var item in expected)
                    Assert.Contains(stored, row => JsonElement.DeepEquals(item, row));
            }
            await Error(server, "context_create", "Name is required", ("input", Context(" ")));
            await Error(server, "context_create", "Purpose is required", ("input", new { name = "Invalid", purpose = " ", reviewStatus = "Draft" }));
            await Error(server, "context_create", "Review status", ("input", new { name = "Invalid", purpose = "Purpose", reviewStatus = "Published" }));
            contextId = Id(await Call(server, "context_create", ("input", Context("Payments"))));
            await Error(server, "concept_create", "200 characters", ("contextId", contextId), ("input", Concept(new string('a', 201), null)));
            await Error(server, "concept_create", "Definition is required", ("contextId", contextId), ("input", new { name = "Invalid", definition = " ", kind = "Entity", reviewStatus = "Draft" }));
            await Error(server, "concept_create", "Kind must", ("contextId", contextId), ("input", Concept("Invalid", "Service")));
            Assert.Equal(contextId, Id(await Call(server, "context_update", ("id", contextId), ("input", Context("Collections")))));
            rootId = Id(await Call(server, "concept_create", ("contextId", contextId), ("input", Concept("Payment", "AggregateRoot"))));
            await Error(server, "concept_create", "name is already", ("contextId", contextId), ("input", Concept(" payment ", "Entity")));
            await Error(server, "concept_update", "not found", ("contextId", SeedContext), ("id", rootId), ("input", Concept("Other", "Entity")));
            var member = await Call(server, "member_create", ("contextId", contextId), ("sourceId", rootId),
                ("input", Concept("Installment", "Entity")), ("role", "Installments"));
            var entityId = Id(member.GetProperty("concept"));
            Assert.Equal(entityId, Assert.Single(member.GetProperty("relationships").EnumerateArray()).GetProperty("targetId").GetString());
            await Error(server, "concept_update", "Reassign", ("contextId", contextId), ("id", rootId), ("input", Concept("Payment", "Entity")));
            await Error(server, "concept_update", "Only classified", ("contextId", contextId), ("id", entityId), ("input", Concept("Installment", "AggregateRoot")));

            await Error(server, "field_create", "120 characters", ("contextId", contextId), ("conceptId", rootId), ("input", new { name = "Field", dataType = new string('a', 121), required = true }));
            await Error(server, "field_create", "Required must", ("contextId", contextId), ("conceptId", rootId), ("input", new { name = "Field", dataType = "text" }));
            fieldId = Id(await Call(server, "field_create", ("contextId", contextId), ("conceptId", rootId), ("input", Field("RecordedAt", true))));
            await Error(server, "field_create", "name is already", ("contextId", contextId), ("conceptId", rootId), ("input", Field(" recordedat ", false)));
            await Error(server, "field_update", "not found", ("contextId", contextId), ("conceptId", entityId), ("id", fieldId), ("input", Field("Wrong", false)));
            await Error(server, "field_delete", "not found", ("contextId", contextId), ("conceptId", entityId), ("id", fieldId));
            await Call(server, "field_update", ("contextId", contextId), ("conceptId", rootId), ("id", fieldId), ("input", Field("CapturedAt", false)));
            await Error(server, "relationship_save", "not found", ("contextId", contextId), ("sourceId", rootId), ("input", Link("Foreign", "CON-FINDING", "References")));
            await Call(server, "relationship_save", ("contextId", contextId), ("sourceId", rootId), ("input", Link("Installments", entityId, "References")));
        }

        await using (var server = await ServerProcess.StartAsync("workspace", extra: environment, capabilities: Apps))
        {
            var model = await Call(server, "model_get");
            Assert.Equal("Collections", model.GetProperty("boundedContexts").EnumerateArray().Single(item => Id(item) == contextId).GetProperty("name").GetString());
            var field = Assert.Single(model.GetProperty("fields").EnumerateArray());
            Assert.Equal(fieldId, Id(field));
            Assert.False(field.GetProperty("required").GetBoolean());
            Assert.Equal("CapturedAt", field.GetProperty("name").GetString());
            Assert.Equal("References", model.GetProperty("relationships").EnumerateArray().Single(item => item.GetProperty("sourceId").GetString() == rootId).GetProperty("kind").GetString());
            await Call(server, "field_delete", ("contextId", contextId), ("conceptId", rootId), ("id", fieldId));
            await Call(server, "relationship_delete", ("contextId", contextId), ("sourceId", rootId), ("role", "Installments"));
            await Call(server, "concept_update", ("contextId", contextId), ("id", rootId), ("input", Concept("Payment", "Entity")));
            var after = await Call(server, "model_get");
            Assert.Empty(after.GetProperty("fields").EnumerateArray());
            Assert.Equal(24, after.GetProperty("relationships").GetArrayLength());
            Assert.Contains(after.GetProperty("concepts").EnumerateArray(), item => item.GetProperty("name").GetString() == "Installment");
        }
    }

    [Fact]
    public async Task Containment_RejectsSecondOwnersCyclesAndPartialMemberCreation()
    {
        await using var server = await ServerProcess.StartAsync("workspace", capabilities: Apps);
        var context = Id(await Call(server, "context_create", ("input", Context("Ownership"))));
        var root = await Create("Root", "AggregateRoot");
        var other = await Create("Other", "AggregateRoot");
        var entity = await Create("Entity", "Entity");
        var a = await Create("A", "ValueObject");
        var b = await Create("B", "ValueObject");
        await SaveLink(root, "Owner", entity, "Contains");
        await SaveLink(root, "Shared", a, "Contains");
        await SaveLink(other, "Shared", a, "Contains");
        await SaveLink(a, "B", b, "Contains");
        await RejectLink(other, "Second owner", entity, "one containing definition");
        await RejectLink(b, "Cycle", a, "cycle");
        await RejectLink(a, "Self", a, "cycle");
        await RejectLink(a, "Entity", entity, "value object");
        await RejectLink(root, "Root child", other, "Aggregate roots");
        await SaveLink(other, "Reference", entity, "References");
        await SaveLink(b, "Back reference", a, "References");

        var before = await Call(server, "model_get");
        await Error(server, "member_create", "Aggregate roots", ("contextId", context), ("sourceId", root), ("role", "Invalid"), ("input", Concept("Invalid", "AggregateRoot")));
        await Error(server, "member_create", "role is already", ("contextId", context), ("sourceId", root), ("role", " Owner "), ("input", Concept("Duplicate role", "ValueObject")));
        await Error(server, "member_create", "name is already", ("contextId", context), ("sourceId", root), ("role", "Unused"), ("input", Concept("Entity", "Entity")));
        Assert.True(JsonElement.DeepEquals(before, await Call(server, "model_get")));

        async Task<string> Create(string name, string kind) =>
            Id(await Call(server, "concept_create", ("contextId", context), ("input", Concept(name, kind))));
        Task<JsonElement> SaveLink(string source, string role, string target, string kind) =>
            Call(server, "relationship_save", ("contextId", context), ("sourceId", source), ("input", Link(role, target, kind)));
        Task RejectLink(string source, string role, string target, string message) =>
            Error(server, "relationship_save", message, ("contextId", context), ("sourceId", source), ("input", Link(role, target, "Contains")));
    }

    [Fact]
    public async Task AppVisibilityDoesNotGrantWritePermission()
    {
        await using var server = await ServerProcess.StartAsync("workspace",
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = "workspace.read" }, capabilities: Apps);
        await Error(server, "context_create", "not authorized", ("input", Context("Denied")));
        Assert.Single((await Call(server, "model_get")).GetProperty("boundedContexts").EnumerateArray());
    }

    private static object Context(string name) => new { name, purpose = "Describe the boundary.", reviewStatus = "Draft" };
    private static object Concept(string name, string? kind) => new { name, definition = "Describe the definition.", kind, reviewStatus = "Draft" };
    private static object Field(string name, bool required) => new { name, dataType = "datetime", required };
    private static object Link(string role, string targetId, string kind) => new { role, targetId, kind };
    private static string Id(JsonElement value) => value.GetProperty("id").GetString()!;

    private static async Task<JsonElement> Call(ServerProcess server, string operation, params (string Name, object Value)[] arguments)
    {
        var result = await server.Client.CallToolAsync("workspace_" + operation, arguments.ToDictionary(pair => pair.Name, pair => (object?)pair.Value));
        Assert.False(result.IsError == true, string.Join(" ", result.Content.OfType<TextContentBlock>().Select(item => item.Text)));
        return result.StructuredContent!.Value;
    }

    private static async Task Error(ServerProcess server, string operation, string message, params (string Name, object Value)[] arguments)
    {
        var result = await server.Client.CallToolAsync("workspace_" + operation, arguments.ToDictionary(pair => pair.Name, pair => (object?)pair.Value));
        Assert.True(result.IsError == true);
        Assert.Contains(message, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }
}
