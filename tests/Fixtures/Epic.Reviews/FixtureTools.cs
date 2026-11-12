using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

[McpServerToolType]
public sealed class FixtureTools
{
    [McpServerTool(Name = "findings_wait")]
    public static async Task<string> WaitAsync(CancellationToken cancellationToken)
    {
        var path = Environment.GetEnvironmentVariable("EPIC_FIXTURE_CANCELLATION_FILE");
        if (path is not null) await File.AppendAllTextAsync(path, "started\r\n", CancellationToken.None);
        try { await new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task.WaitAsync(cancellationToken); return "done"; }
        catch (OperationCanceledException)
        {
            if (path is not null) await File.AppendAllTextAsync(path, "cancelled\r\n", CancellationToken.None);
            throw;
        }
    }
}
