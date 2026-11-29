using Epic.Designer;
using Microsoft.Extensions.Logging;

namespace Epic.Modules.Designer;

/// <summary>
/// Writes what a Designer workflow left out of its answer to the host's log.
/// </summary>
/// <param name="logger">The host's logger for Designer diagnostics.</param>
internal sealed partial class LoggedDesignerDiagnostics(ILogger<LoggedDesignerDiagnostics> logger) : IDesignerDiagnostics
{
    /// <inheritdoc />
    public void ProviderBudgetExpired(string check, int completed, int requested) =>
        BudgetExpired(logger, check, completed, requested);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The time budget of the {Check} check expired after {Completed} of {Requested} items.")]
    private static partial void BudgetExpired(ILogger logger, string check, int completed, int requested);
}
