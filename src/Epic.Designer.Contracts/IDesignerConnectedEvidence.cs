namespace Epic.Designer.Contracts;

/// <summary>
/// Records evidence on the host a PC is connected to: the PC reads the provider with its own access and sends the
/// complete assessment, which the host stores.
/// </summary>
/// <remarks>
/// Every source ID is an ID of the host. The reads answer what the host recorded and ask no provider.
/// </remarks>
public interface IDesignerConnectedEvidence : IDesignerEvidence
{
    /// <summary>
    /// Reads the selected code at the provider and records the assessment on the host.
    /// </summary>
    /// <param name="request">The assessment. Its update ID makes a repeat safe.</param>
    /// <param name="domainId">ID of the domain that owns the scenario.</param>
    /// <param name="scenarioId">ID of the scenario whose flows hold the step.</param>
    /// <param name="includeSource">True sends the text of the selected lines to the host. False leaves it out.</param>
    /// <param name="progress">Receives the stages of the provider read, or null.</param>
    /// <param name="cancellationToken">Cancels the provider read and the request.</param>
    /// <returns>The assessment as the host recorded it, with the person the host signed in as its author.</returns>
    Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string domainId, string scenarioId, bool includeSource,
        IProgress<DesignerProgress>? progress, CancellationToken cancellationToken);
}
