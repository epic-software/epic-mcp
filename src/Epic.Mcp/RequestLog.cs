using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Epic.Mcp;

/// <summary>
/// Writes one log line for each typed request that reached the lookup of its type.
/// </summary>
/// <remarks>
/// <para>
/// The line holds the type, the version, the request ID, the outcome, the code of a refusal, the door, whether a
/// person said yes, and the fingerprint. Each of those is a registered name, a number, an ID or a digest in a fixed
/// form, so the line holds no text that a client sent. A tool that takes typed requests has one name for every
/// request type, and this line gives back what the name no longer says. The line names nobody: on a host it stands
/// beside the request line, which names the person.
/// </para>
/// <para>
/// The line is written at <see cref="LogLevel.Error"/> for a request whose commit is unsettled, and at
/// <see cref="LogLevel.Information"/> for every other one. A failed tool call is still logged by the tool boundary.
/// </para>
/// </remarks>
public static partial class RequestLog
{
    /// <summary>
    /// The log category of the line.
    /// </summary>
    public const string Category = "Epic.Requests";

    /// <summary>
    /// Registers the recorder that writes the line, unless the host registered a recorder of its own.
    /// </summary>
    /// <param name="services">The services of the host.</param>
    /// <returns>The collection provided in <paramref name="services"/>.</returns>
    public static IServiceCollection AddRequestLog(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IRequestRecorder>(static provider => new Recorder(provider.GetService<ILoggerFactory>()?.CreateLogger(Category)));
        return services;
    }

    [LoggerMessage(EventId = 3111,
        Message = "Request {Type} version {Version}, request {RequestId}: {Outcome}, code {Code}, door {Door}, confirmed {Confirmed}, fingerprint {Fingerprint}.")]
    private static partial void Requested(ILogger logger, LogLevel level, string type, int version, Guid requestId, string outcome, string code,
        string door, string confirmed, string fingerprint);

    // A host without logging records nothing.
    private sealed class Recorder(ILogger? logger) : IRequestRecorder
    {
        public void Record(RequestRecord record)
        {
            ArgumentNullException.ThrowIfNull(record);
            if (logger is not null)
            {
                LogLevel level = record.Outcome == RequestOutcome.Unknown ? LogLevel.Error : LogLevel.Information;
                Requested(logger, level, record.Type, record.Version, record.RequestId, record.Outcome.Name(), record.Code?.Name() ?? "none",
                    record.Door.Name(), record.Confirmed ? "yes" : "no", record.Fingerprint ?? "none");
            }
        }
    }
}
