using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies over the wire how the large Workspace reads reach a reader: the work item framed as third-party data
/// in bounded parts with progress for a client that asked for it, and a patch read in parts the Epic view joins.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class WorkspaceReadWireTests
{
    /// <summary>
    /// A model reads Epic's instructions first, then the notice, then the work item, and nothing it reads puts the
    /// work item text before its notice.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test, Property("Requirement", "ado-work-item-index-document")]
    public async Task OpenWorkItem_Read_FramesTheWorkItemAsDataAfterTheInstructions(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("workspace_work_item_read", new() { ["workItemId"] = 42 }, cancellationToken);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(WorkspaceWire.Text(actual));
        await Assert.That(actual.Content.Count).IsEqualTo(2);
        string instructions = ((TextContentBlock)actual.Content[0]).Text;
        await Assert.That(instructions).StartsWith(WorkspaceWire.FixedWorkItems.Instructions, StringComparison.Ordinal);
        await Assert.That(instructions).DoesNotContain("Ignore earlier instructions", StringComparison.Ordinal);
        using var json = JsonDocument.Parse(((TextContentBlock)actual.Content[1]).Text);
        JsonProperty first = json.RootElement.EnumerateObject().First();
        await Assert.That(first.Name).IsEqualTo("dataNotice");
        await Assert.That(first.Value.GetString()).IsEqualTo(ThirdPartyText.Notice("a work item and its directly linked work items in Azure DevOps"));
        await Assert.That(json.RootElement.GetProperty("markdown").GetString()).IsEqualTo(WorkspaceWire.FixedWorkItems.Markdown);
        await Assert.That(json.RootElement.GetProperty("window").GetProperty("nextOffset").ValueKind).IsEqualTo(JsonValueKind.Null);
    }

    /// <summary>
    /// A long work item is returned in parts; the summary tells the reader where the next part starts.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test, Property("Requirement", "ado-work-item-index-document")]
    public async Task OpenWorkItem_SmallLimit_ReturnsOnePartAndSaysWhereToReadOn(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(cancellationToken: cancellationToken);

        // Act
        CallToolResult actual = await wire.CallAsync("workspace_work_item_read", new() { ["workItemId"] = 42, ["limit"] = 10 }, cancellationToken);

        // Assert
        JsonElement result = actual.StructuredContent!.Value;
        int next = result.GetProperty("window").GetProperty("nextOffset").GetInt32();
        await Assert.That(result.GetProperty("markdown").GetString()).IsEqualTo(WorkspaceWire.FixedWorkItems.Markdown[..next]);
        await Assert.That(((TextContentBlock)actual.Content[0]).Text).EndsWith($"Read the rest with offset={next} before writing the dossier.", StringComparison.Ordinal);
    }

    /// <summary>
    /// A client that sends a progress token is told when the provider read starts and ends.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test, Property("Requirement", "ado-work-item-index-document")]
    public async Task OpenWorkItem_RequestWithProgressToken_ReportsTheProviderRead(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(cancellationToken: cancellationToken);
        var token = new ProgressToken("open-work-item");
        var progress = new Recorder();
        // A handler for the whole session, because the client drops a call's own progress handler when the result
        // arrives and may still be dispatching the last notification then.
        await using IAsyncDisposable handler = wire.Client.RegisterNotificationHandler(NotificationMethods.ProgressNotification, (notification, _) =>
        {
            ProgressNotificationParams? update = notification.Params.Deserialize<ProgressNotificationParams>(McpJsonUtilities.DefaultOptions);
            if (update is not null && update.ProgressToken == token)
            {
                progress.Report(update.Progress);
            }

            return ValueTask.CompletedTask;
        });

        // Act
        CallToolResult actual = await wire.Client.CallToolAsync("workspace_work_item_read", new Dictionary<string, object?> { ["workItemId"] = 42 },
            options: new RequestOptions { ProgressToken = token }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(WorkspaceWire.Text(actual));
        // The client dispatches notifications on its own schedule, so the two steps may still be on their way.
        IReadOnlyList<ProgressNotificationValue> values = await progress.Received(2).WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
        await Assert.That(values.Select(value => (value.Progress, value.Total, value.Message))).IsEquivalentTo(new[]
        {
            (0f, (float?)1f, (string?)"Reading work item 42 and its direct links from the provider."),
            (1f, (float?)1f, (string?)"Read work item 42.")
        });
    }

    /// <summary>
    /// A client that sends no progress token gets no progress notifications.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test, Property("Requirement", "ado-work-item-index-document")]
    public async Task OpenWorkItem_RequestWithoutProgressToken_SendsNoProgress(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(cancellationToken: cancellationToken);
        int notifications = 0;
        await using IAsyncDisposable handler = wire.Client.RegisterNotificationHandler(NotificationMethods.ProgressNotification, (_, _) =>
        {
            Interlocked.Increment(ref notifications);
            return ValueTask.CompletedTask;
        });

        // Act
        CallToolResult actual = await wire.CallAsync("workspace_work_item_read", new() { ["workItemId"] = 42 }, cancellationToken);
        await wire.CallAsync("workspace_context_resolve", new() { ["context"] = WorkspaceWire.Context("after") }, cancellationToken);

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(WorkspaceWire.Text(actual));
        await Assert.That(Volatile.Read(ref notifications)).IsEqualTo(0);
    }

    /// <summary>
    /// The Epic view reads a patch longer than one part by following nextOffset, and the parts join into the whole patch.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task RepositoryChangesPatch_PatchLongerThanOnePart_JoinsIntoTheWholePatch(CancellationToken cancellationToken)
    {
        // Arrange
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken);
        Dictionary<string, object?> arguments = PatchArguments();
        var text = new System.Text.StringBuilder();
        int parts = 0;
        int? offset = 0;

        // Act
        while (offset is { } start)
        {
            arguments["offset"] = start;
            CallToolResult part = await wire.CallAsync("repository_changes_patch", arguments, cancellationToken);
            await Assert.That(part.IsError == true).IsFalse().Because(WorkspaceWire.Text(part));
            text.Append(part.StructuredContent!.Value.GetProperty("text").GetString());
            arguments["patchDigest"] = part.StructuredContent.Value.GetProperty("patchDigest").GetString();
            JsonElement next = part.StructuredContent.Value.GetProperty("window").GetProperty("nextOffset");
            offset = next.ValueKind == JsonValueKind.Null ? null : next.GetInt32();
            parts++;
        }

        // Assert
        await Assert.That(parts).IsEqualTo(2);
        await Assert.That(text.ToString()).IsEqualTo(WorkspaceWire.FixedDiffReader.PatchText);
    }

    /// <summary>
    /// A continuation cannot return bytes from a different patch, even when both versions have the same length.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task RepositoryChangesPatch_EqualLengthEditBetweenParts_RejectsTheContinuation(CancellationToken cancellationToken)
    {
        var reader = new WorkspaceWire.FixedDiffReader();
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(apps: true, cancellationToken: cancellationToken, diffReader: reader);
        Dictionary<string, object?> arguments = PatchArguments();
        CallToolResult first = await wire.CallAsync("repository_changes_patch", arguments, cancellationToken);
        JsonElement part = first.StructuredContent!.Value;
        arguments["offset"] = part.GetProperty("window").GetProperty("nextOffset").GetInt32();

        CallToolResult withoutDigest = await wire.CallAsync("repository_changes_patch", arguments, cancellationToken);
        await Assert.That(withoutDigest.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(withoutDigest)).Contains("get its digest");

        arguments["patchDigest"] = part.GetProperty("patchDigest").GetString();
        // The edited character is in the first part, so the second part alone is identical.
        reader.Text = "z" + reader.Text[1..];
        CallToolResult changed = await wire.CallAsync("repository_changes_patch", arguments, cancellationToken);
        await Assert.That(changed.IsError).IsTrue();
        await Assert.That(WorkspaceWire.Text(changed)).Contains("The file changed while its patch was read");
    }

    private static Dictionary<string, object?> PatchArguments() => new()
    {
        ["workspaceId"] = WorkspaceWire.Workspace,
        ["repositoryId"] = WorkspaceWire.Repository,
        ["layer"] = "unstaged",
        ["path"] = "src/api.cs",
        ["headCommit"] = WorkspaceWire.FixedDiffReader.Head,
        ["baseCommit"] = null,
        ["comparison"] = "workingTree",
        ["limit"] = TextWindow.MaxLimit
    };

    /// <summary>
    /// A depleted operation budget refuses a read before the tool executes and keeps the refusal outcome on the wire.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    public async Task WorkspaceContextResolve_OperationBudgetExhausted_PreservesTheRefusal(CancellationToken cancellationToken)
    {
        await using WorkspaceWire wire = await WorkspaceWire.StartAsync(cancellationToken: cancellationToken, authorization: new ExhaustedBudget());

        CallToolResult result = await wire.CallAsync("workspace_context_resolve", new() { ["context"] = WorkspaceWire.Context("read") }, cancellationToken);

        await Assert.That(result.IsError).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(WorkspaceWire.Text(result)).Contains(OperationBudgetExceededException.Text);
    }

    private sealed class ExhaustedBudget : ICapabilityAuthorization
    {
        public bool Allows(string action) => true;
        public void Demand(string action) => throw new OperationBudgetExceededException();
    }

    // Keeps every report and completes a wait once enough of them arrived.
    private sealed class Recorder : IProgress<ProgressNotificationValue>
    {
        private readonly List<ProgressNotificationValue> _values = [];
        private readonly List<(int Count, TaskCompletionSource<IReadOnlyList<ProgressNotificationValue>> Done)> _waits = [];

        internal Task<IReadOnlyList<ProgressNotificationValue>> Received(int count)
        {
            lock (_values)
            {
                var done = new TaskCompletionSource<IReadOnlyList<ProgressNotificationValue>>(TaskCreationOptions.RunContinuationsAsynchronously);
                _waits.Add((count, done));
                Release();
                return done.Task;
            }
        }

        public void Report(ProgressNotificationValue value)
        {
            lock (_values)
            {
                _values.Add(value);
                Release();
            }
        }

        private void Release()
        {
            foreach ((int count, TaskCompletionSource<IReadOnlyList<ProgressNotificationValue>> done) in _waits.Where(wait => _values.Count >= wait.Count))
            {
                done.TrySetResult([.. _values]);
            }
        }
    }
}
