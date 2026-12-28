using System.Diagnostics;
using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

/// <summary>
/// Verifies repository changes through the published MCP host and a real local checkout.
/// </summary>
[Property("Requirement", "repository-changes")]
[ParallelGroup("Application")]
[ClassDataSource<ApplicationHost>(Shared = SharedType.PerTestSession)]
public sealed class RepositoryChangesTests(ApplicationHost host)
{
    private ServerProcess Sut => host.Server;

    [Test]
    public async Task ReadsSeparateLayersAndACommittedComparisonFromTheRegisteredCheckout()
    {
        // Arrange
        var root = Path.Combine(PreparedPackages.WorkRoot, $"repository-changes-{Guid.NewGuid():N}");
        var checkout = Directory.CreateDirectory(Path.Combine(root, "checkout")).FullName;
        var otherCheckout = Directory.CreateDirectory(Path.Combine(root, "other-checkout")).FullName;
        await Git(otherCheckout, "init", "--template=", "-b", "other");
        await Git(checkout, "init", "--template=", "--object-format=sha1", "-b", "main");
        Directory.CreateDirectory(Path.Combine(checkout, ".git", "info"));
        await Write(checkout, ".git/info/attributes", "* -text\r\n");
        await Write(checkout, ".gitignore", "ignored.txt\r\n");
        await Write(checkout, "both.txt", "base line\r\n");
        await Write(checkout, "before.txt", "contents survive the rename\r\n");
        await Git(checkout, "add", "--", ".");


        Guid draft = Data(await Sut.Client.CallToolAsync("workspace_create")).GetProperty("draftId").GetGuid();
        JsonElement workspace = Data(await Sut.Client.CallToolAsync("workspace_launch", new Dictionary<string, object?>
        {
            ["draftId"] = draft,
            ["name"] = "Changes fixture",
            ["repositories"] = new[]
            {
                new { path = checkout, name = "Local repository", shortKey = "LOCAL" },
                new { path = otherCheckout, name = "Other repository", shortKey = "OTHER" }
            }
        }));
        var repositories = workspace.GetProperty("repositories").EnumerateArray()
            .ToDictionary(item => item.GetProperty("name").GetString()!, item => item.GetProperty("id").GetGuid());
        Guid repositoryId = repositories["Local repository"];
        JsonElement other = Data(await Sut.Client.CallToolAsync("repository_changes_list", new Dictionary<string, object?>
        {
            ["workspaceId"] = draft,
            ["repositoryId"] = repositories["Other repository"],
            ["comparison"] = "workingTree"
        }));

        // Act
        var actual = other.GetProperty("branch").GetString();

        // Assert
        await Assert.That(actual).IsEqualTo("other");
        await Assert.That(other.GetProperty("files").EnumerateArray()).IsEmpty();
        await Assert.That(Data(await Sut.Client.CallToolAsync("repository_commits_list", new Dictionary<string, object?>
        {
            ["workspaceId"] = draft,
            ["repositoryId"] = repositories["Other repository"]
        })).GetProperty("commits").EnumerateArray()).IsEmpty();
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        Dictionary<string, object?> scope = new() { ["workspaceId"] = draft, ["repositoryId"] = repositoryId };
        JsonElement unborn = await WebPayload.CaptureAsync(Sut.Client, "repository_changes_list", "unborn",
            new(scope) { ["comparison"] = "workingTree" }, token);
        await WebPayload.CaptureAsync(Sut.Client, "repository_commits_list", "unborn", scope, token);
        await WebPayload.CaptureAsync(Sut.Client, "repository_main_activity", "unborn", scope, token);
        await WebPayload.CaptureAsync(Sut.Client, "repository_changes_patch", "staged",
            new(scope) { ["comparison"] = "workingTree", ["layer"] = "staged", ["path"] = "both.txt", ["headCommit"] = null, ["baseCommit"] = null }, token);
        Dictionary<string, string> paths = new(StringComparer.OrdinalIgnoreCase)
        {
            [root] = "fixture",
            [Path.GetDirectoryName(root)!] = "fixture-parent",
            [checkout] = "fixture/checkout",
            [otherCheckout] = "fixture/other-checkout",
        };
        await WebPayload.CaptureAsync(Sut.Client, "workspace_browse_folders", "seeded",
            new() { ["path"] = root }, token, value => WebPayload.Normalize(value, paths));
        await Assert.That(unborn.GetProperty("headCommit").GetString()).IsNull();
        await Assert.That((await Patch(unborn, "staged", "both.txt")).GetProperty("text").GetString()).Contains("+base line");

        await Git(checkout, "commit", "-m", "Base");
        var baseSha = await Git(checkout, "rev-parse", "HEAD");
        JsonElement commitPage = await WebPayload.CaptureAsync(Sut.Client, "repository_commits_list", "populated", scope, token,
            value => WebPayload.Normalize(value, new Dictionary<string, string>
            {
                [baseSha] = "1111111111111111111111111111111111111111",
                [value.GetProperty("commits")[0].GetProperty("shortSha").GetString()!] = "1111111",
                // Git writes the commit time with the runner's time zone offset.
                [value.GetProperty("commits")[0].GetProperty("committedAt").GetString()!] = "2026-01-01T00:00:00+00:00"
            }));
        string shortSha = commitPage.GetProperty("commits")[0].GetProperty("shortSha").GetString()!;
        await Assert.That(shortSha.Length).IsGreaterThan(0);
        await Assert.That(baseSha.StartsWith(shortSha, StringComparison.Ordinal)).IsTrue();
        await Assert.That((await ReadList("previousCommit")).IsError).IsTrue();
        await Assert.That((await List("againstCommit", baseSha)).GetProperty("files").EnumerateArray()).IsEmpty();
        await Git(checkout, "branch", "feature");
        await Write(checkout, "main-only.txt", "new on main\r\n");
        await Git(checkout, "add", "--", "main-only.txt");
        await Git(checkout, "commit", "-m", "Advance main");
        await Git(checkout, "update-ref", "refs/remotes/origin/main", "refs/heads/main");
        await Git(checkout, "switch", "feature");
        await Write(checkout, "feature.txt", "branch commit\r\n");
        await Git(checkout, "add", "--", "feature.txt");
        await Git(checkout, "commit", "-m", "Advance feature");
        await Write(checkout, "both.txt", "staged line\r\n");
        await Git(checkout, "add", "--", "both.txt");
        await Write(checkout, "both.txt", "base line\r\n");
        await Git(checkout, "mv", "before.txt", "after.txt");
        await Write(checkout, "after.txt", "contents survive the rename\r\nunstaged rename edit\r\n");
        await Write(checkout, "new file.txt", "untracked line\r\n");
        await Write(checkout, "ignored.txt", "ignored line\r\n");
        await Write(checkout, "large.txt", new string('a', 270_000) + "\r\n");
        await File.WriteAllBytesAsync(Path.Combine(checkout, "binary.dat"), [0, 1, 2, 3]);
        var indexPath = Path.Combine(checkout, ".git", "index");
        var index = await File.ReadAllBytesAsync(indexPath);

        JsonElement local = await List("workingTree");
        JsonElement[] localFiles = local.GetProperty("files").EnumerateArray().ToArray();
        await Assert.That(local.GetProperty("branch").GetString()).IsEqualTo("feature");
        await Assert.That(localFiles.Where(file => FilePath(file) == "both.txt")
            .Select(file => file.GetProperty("layer").GetString()!)).IsEquivalentTo(new[] { "staged", "unstaged" }, CollectionOrdering.Matching);
        await Assert.That(localFiles).DoesNotContain(file => FilePath(file) == "ignored.txt");
        JsonElement rename = await Assert.That(localFiles.Where(file => FilePath(file) == "after.txt" && file.GetProperty("layer").GetString() == "staged")).HasSingleItem();
        await Assert.That(rename.GetProperty("oldPath").GetString()).IsEqualTo("before.txt");
        await Assert.That((await Patch(local, "staged", "after.txt")).GetProperty("text").GetString()).Contains("rename from before.txt");
        await Assert.That((await Patch(local, "unstaged", "after.txt")).GetProperty("text").GetString()).Contains("+unstaged rename edit");
        await Assert.That((await Patch(local, "staged", "both.txt")).GetProperty("text").GetString()).Contains("+staged line");
        await Assert.That((await Patch(local, "unstaged", "both.txt")).GetProperty("text").GetString()).Contains("+base line");
        await Assert.That((await Patch(local, "unstaged", "new file.txt")).GetProperty("text").GetString()).Contains("+untracked line");
        await Assert.That((await Patch(local, "unstaged", "binary.dat")).GetProperty("state").GetString()).IsEqualTo("binary");
        await Assert.That((await Patch(local, "unstaged", "large.txt")).GetProperty("state").GetString()).IsEqualTo("tooLarge");

        JsonElement committed = await List("againstMain");
        await Assert.That(committed.GetProperty("baseRef").GetString()).IsEqualTo("origin/main");
        await Assert.That(FilePath(committed.GetProperty("files").EnumerateArray().Single())).IsEqualTo("feature.txt");
        await Assert.That((await Patch(committed, "committed", "feature.txt")).GetProperty("text").GetString()).Contains("+branch commit");
        JsonElement previous = await List("previousCommit");
        await Assert.That(previous.GetProperty("baseCommit").GetString()).IsEqualTo(baseSha);
        await Assert.That(FilePath(previous.GetProperty("files").EnumerateArray().Single())).IsEqualTo("feature.txt");
        await Assert.That((await Patch(previous, "committed", "feature.txt")).GetProperty("text").GetString()).Contains("+branch commit");
        var mainSha = await Git(checkout, "rev-parse", "main");
        JsonElement selected = await List("againstCommit", mainSha[..8]);
        await Assert.That(selected.GetProperty("baseCommit").GetString()).IsEqualTo(mainSha);
        await Assert.That(selected.GetProperty("commit").GetString()).IsEqualTo(mainSha);
        await Assert.That(selected.GetProperty("files").EnumerateArray()).Contains(file => FilePath(file) == "main-only.txt" && file.GetProperty("status").GetString() == "D");
        await Assert.That((await Patch(selected, "committed", "main-only.txt")).GetProperty("text").GetString()).Contains("-new on main");
        JsonElement activity = Data(await Sut.Client.CallToolAsync("repository_main_activity", scope, cancellationToken: token));
        await Assert.That(activity.GetProperty("baseRef").GetString()).IsEqualTo("origin/main");
        JsonElement[] activityCommits = [.. activity.GetProperty("commits").EnumerateArray()];
        await Assert.That(activityCommits.Select(commit => commit.GetProperty("sha").GetString()!))
            .IsEquivalentTo([mainSha, baseSha], CollectionOrdering.Matching);
        await Assert.That((await Sut.Client.CallToolAsync("repository_main_activity",
            new Dictionary<string, object?>(scope) { ["workspaceId"] = Guid.NewGuid() }, cancellationToken: token)).IsError).IsTrue();

        JsonElement suggestions = await Commits(null);
        await Assert.That(suggestions.GetArrayLength()).IsEqualTo(3);
        foreach (JsonElement commit in suggestions.EnumerateArray())
        {
            await Assert.That(commit.GetProperty("author").GetString()!).IsNotEmpty();
        }
        await Assert.That((await Commits("aDvAnCe")).GetArrayLength()).IsEqualTo(2);
        await Assert.That(((await Commits(baseSha[..8])).EnumerateArray().Single()).GetProperty("sha").GetString()).IsEqualTo(baseSha);
        await Assert.That((await Commits("--all")).EnumerateArray()).IsEmpty();
        await Assert.That((await ReadList("againstCommit", "--help")).IsError).IsTrue();
        await Assert.That((await ReadList("againstCommit")).IsError).IsTrue();
        await Assert.That((await ReadList("unknown")).IsError).IsTrue();
        await Assert.That(await File.ReadAllBytesAsync(indexPath)).IsEquivalentTo(index, CollectionOrdering.Matching);

        CallToolResult unrelated = await Sut.Client.CallToolAsync("repository_changes_list", new Dictionary<string, object?>
        {
            ["workspaceId"] = Guid.NewGuid(),
            ["repositoryId"] = repositoryId,
            ["comparison"] = "workingTree"
        });
        await Assert.That(unrelated.IsError).IsTrue();
        await Assert.That((await Sut.Client.CallToolAsync("repository_commits_list", new Dictionary<string, object?>
        {
            ["workspaceId"] = Guid.NewGuid(),
            ["repositoryId"] = repositoryId,
            ["query"] = "Base"
        })).IsError).IsTrue();
        await Assert.That((await Sut.Client.CallToolAsync("repository_commits_list", new Dictionary<string, object?>
        {
            ["workspaceId"] = draft,
            ["repositoryId"] = repositoryId,
            ["query"] = new string('a', 201)
        })).IsError).IsTrue();
        CallToolResult outside = await ReadPatch(local, "unstaged", "../epic.db");
        await Assert.That(outside.IsError).IsTrue();
        await Git(checkout, "update-ref", "-d", "refs/remotes/origin/main");
        await Assert.That((await List("againstMain")).GetProperty("baseRef").GetString()).IsEqualTo("main");
        await Git(checkout, "branch", "-m", "main", "master");
        await Git(checkout, "update-ref", "refs/remotes/origin/master", "refs/heads/master");
        await Assert.That((await List("againstMain")).GetProperty("baseRef").GetString()).IsEqualTo("origin/master");
        await Git(checkout, "update-ref", "-d", "refs/remotes/origin/master");
        await Assert.That((await List("againstMain")).GetProperty("baseRef").GetString()).IsEqualTo("master");
        await Git(checkout, "branch", "main", "HEAD");
        await Assert.That((await List("againstMain")).GetProperty("baseRef").GetString()).IsEqualTo("main");
        await Assert.That((await List("againstMain")).GetProperty("files").EnumerateArray()).IsEmpty();
        await Git(checkout, "branch", "-D", "main", "master");
        await Assert.That((await ReadList("againstMain")).IsError).IsTrue();
        await Git(checkout, "update-ref", "HEAD", baseSha);
        await Assert.That((await ReadPatch(previous, "committed", "feature.txt")).IsError).IsTrue();

        async Task<CallToolResult> ReadList(string comparison, string? commit = null) => await Sut.Client.CallToolAsync("repository_changes_list",
            new Dictionary<string, object?> { ["workspaceId"] = draft, ["repositoryId"] = repositoryId, ["comparison"] = comparison, ["commit"] = commit });
        async Task<JsonElement> List(string comparison, string? commit = null) => Data(await ReadList(comparison, commit));
        async Task<JsonElement> Commits(string? query) => Data(await Sut.Client.CallToolAsync("repository_commits_list",
            new Dictionary<string, object?> { ["workspaceId"] = draft, ["repositoryId"] = repositoryId, ["query"] = query })).GetProperty("commits");

        async Task<JsonElement> Patch(JsonElement list, string layer, string path) => Data(await ReadPatch(list, layer, path));

        async Task<CallToolResult> ReadPatch(JsonElement list, string layer, string path) => await Sut.Client.CallToolAsync("repository_changes_patch",
            new Dictionary<string, object?>
            {
                ["workspaceId"] = draft,
                ["repositoryId"] = repositoryId,
                ["layer"] = layer,
                ["path"] = path,
                ["headCommit"] = list.GetProperty("headCommit").GetString(),
                ["baseCommit"] = list.GetProperty("baseCommit").GetString(),
                ["comparison"] = list.GetProperty("comparison").GetString(),
                ["commit"] = list.GetProperty("commit").GetString()
            });
    }

    [Test]
    public async Task MainActivityUsesOnlyTheKnownDefaultBranchAndKeepsFirstParentOrder()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string checkout = Directory.CreateDirectory(Path.Combine(PreparedPackages.WorkRoot, $"repository-activity-{Guid.NewGuid():N}")).FullName;
        await Git(checkout, "init", "--template=", "-b", "main");
        await Git(checkout, "commit", "--allow-empty", "-m", "Start history");
        string root = await Git(checkout, "rev-parse", "HEAD");
        await Git(checkout, "commit", "--allow-empty", "-m", "Unrelated main change");
        await Git(checkout, "switch", "-c", "trunk", root);
        await Git(checkout, "commit", "--allow-empty", "-m", "Trunk change");
        string trunk = await Git(checkout, "rev-parse", "HEAD");
        await Git(checkout, "switch", "-c", "topic", root);
        await Git(checkout, "commit", "--allow-empty", "-m", "Topic change");
        await Git(checkout, "switch", "trunk");
        await Git(checkout, "merge", "--no-ff", "--no-gpg-sign", "-m", "Merge topic", "topic");
        string merge = await Git(checkout, "rev-parse", "HEAD");
        await Git(checkout, "update-ref", "refs/remotes/origin/trunk", merge);
        await Git(checkout, "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/trunk");
        await Git(checkout, "switch", "main");
        await Git(checkout, "branch", "-D", "trunk");

        Guid workspaceId = Data(await Sut.Client.CallToolAsync("workspace_create", cancellationToken: token)).GetProperty("draftId").GetGuid();
        JsonElement workspace = Data(await Sut.Client.CallToolAsync("workspace_launch", new Dictionary<string, object?>
        {
            ["draftId"] = workspaceId,
            ["name"] = "Main activity fixture",
            ["repositories"] = new[] { new { path = checkout, name = "Local history", shortKey = "HISTORY" } }
        }, cancellationToken: token));
        Guid repositoryId = workspace.GetProperty("repositories")[0].GetProperty("id").GetGuid();
        Dictionary<string, object?> scope = new() { ["workspaceId"] = workspaceId, ["repositoryId"] = repositoryId };

        JsonElement remote = await Activity();
        await Assert.That(remote.GetProperty("baseRef").GetString()).IsEqualTo("origin/trunk");
        await Assert.That(CommitIds(remote)).IsEquivalentTo([merge, trunk, root], CollectionOrdering.Matching);

        await Git(checkout, "update-ref", "-d", "refs/remotes/origin/trunk");
        JsonElement absent = await Activity();
        await Assert.That(absent.GetProperty("baseRef").GetString()).IsEqualTo("origin/trunk");
        await Assert.That(CommitIds(absent)).IsEmpty();
        JsonElement comparison = Data(await Sut.Client.CallToolAsync("repository_changes_list",
            new Dictionary<string, object?>(scope) { ["comparison"] = "againstMain" }, cancellationToken: token));
        await Assert.That(comparison.GetProperty("baseRef").GetString()).IsEqualTo("main");

        await Git(checkout, "branch", "trunk", merge);
        JsonElement local = await Activity();
        await Assert.That(local.GetProperty("baseRef").GetString()).IsEqualTo("trunk");
        await Assert.That(CommitIds(local)).IsEquivalentTo([merge, trunk, root], CollectionOrdering.Matching);

        async Task<JsonElement> Activity() => Data(await Sut.Client.CallToolAsync("repository_main_activity", scope, cancellationToken: token));

        static IEnumerable<string> CommitIds(JsonElement result) =>
            result.GetProperty("commits").EnumerateArray().Select(commit => commit.GetProperty("sha").GetString()!);
    }

    private static string? FilePath(JsonElement file) => file.GetProperty("path").GetString();

    private static JsonElement Data(CallToolResult result) => result.StructuredContent!.Value;

    private static Task Write(string checkout, string path, string text) => File.WriteAllTextAsync(Path.Combine(checkout, path), text);

    private static async Task<string> Git(string checkout, params string[] arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = checkout,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var option in new[] { "-c", "user.name=Epic Test", "-c", "user.email=epic@example.invalid", "-c", "core.autocrlf=false", "-c", "commit.gpgSign=false" })
        {
            start.ArgumentList.Add(option);
        }

        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        await Assert.That(process.ExitCode == 0).IsTrue().Because((await error) + (await output));
        return (await output).Trim();
    }
}
