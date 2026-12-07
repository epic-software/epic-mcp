using System.Diagnostics;
using Epic.Mcp.Host;
using Microsoft.Extensions.Logging;

namespace Epic.UnitTests;

/// <summary>
/// Verifies that local operation warnings only come from failed Epic activities.
/// </summary>
[Property("Requirement", "failure-tracing-operations")]
public sealed class OperationFailureLogTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Start_GitFailure_LogsStderrOnlyAtDebugLevel(bool debug)
    {
        using var capture = new FailureLogCapture();
        using ILoggerFactory loggers = LoggerFactory.Create(builder => builder.AddProvider(capture)
            .SetMinimumLevel(debug ? LogLevel.Debug : LogLevel.Information));
        using var source = new ActivitySource("Epic.Test.Git");
        string command = Guid.NewGuid().ToString();
        using (OperationFailureLog.Start(loggers))
        {
            using Activity activity = source.StartActivity("git " + command)!;
            activity.SetTag("epic.git.command", command);
            activity.SetTag("epic.git.reason", "DubiousOwnership");
            activity.SetTag("process.exit.code", 128);
            activity.SetCustomProperty("epic.git.stderr", "masked Git diagnostic");
            activity.SetStatus(ActivityStatusCode.Error);
        }

        FailureLogCapture.Entry[] entries = capture.Entries.Where(item => item.Message.Contains(command, StringComparison.Ordinal)).ToArray();
        FailureLogCapture.Entry warning = await Assert.That(entries.Where(item => item.Level == LogLevel.Warning)).HasSingleItem();
        await Assert.That(warning.Message).Contains("DubiousOwnership").And.DoesNotContain("masked Git diagnostic", StringComparison.Ordinal);
        await Assert.That(entries.Count(item => item.Level == LogLevel.Debug)).IsEqualTo(debug ? 1 : 0);
    }

    [Test]
    public async Task Start_RecordsFailureFactsAndStopsListeningOnDisposal()
    {
        using var capture = new FailureLogCapture();
        using ILoggerFactory loggers = LoggerFactory.Create(builder => builder.AddProvider(capture));
        using var epic = new ActivitySource("Epic.Test");
        using var foreign = new ActivitySource("Foreign.Test");
        string failed = Guid.NewGuid().ToString();
        using (OperationFailureLog.Start(loggers))
        {
            using (Activity activity = epic.StartActivity(failed)!)
            {
                activity.SetTag("epic.failure.kind", "Unavailable");
                activity.SetTag("http.response.status_code", 503);
                activity.SetTag("epic.error.chain", "System.Net.Http.HttpRequestException");
                activity.SetTag("epic.error.http_request_error", "NameResolutionError");
                activity.SetTag("epic.error.socket_error", "HostNotFound");
                activity.SetTag("epic.error.json_path", "$[0].title");
                activity.SetStatus(ActivityStatusCode.Error);
            }

            using Activity? success = epic.StartActivity(failed + " success");
            using Activity? other = foreign.StartActivity(failed + " foreign");
            other?.SetStatus(ActivityStatusCode.Error);
        }

        using (Activity? afterDispose = epic.StartActivity(failed + " disposed"))
        {
            afterDispose?.SetStatus(ActivityStatusCode.Error);
        }

        FailureLogCapture.Entry entry = await Assert.That(capture.Entries.Where(item => item.Message.Contains(failed, StringComparison.Ordinal)))
            .HasSingleItem();
        await Assert.That(entry.Category).IsEqualTo("Epic.Operations");
        await Assert.That(entry.Event.Id).IsEqualTo(3201);
        await Assert.That(entry.Level).IsEqualTo(LogLevel.Warning);
        await Assert.That(entry.Message).Contains("status 503").And.Contains("NameResolutionError").And.Contains("HostNotFound").And.Contains("$[0].title");
    }
}
