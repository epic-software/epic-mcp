using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Answers the flow rules from the retained flows and steps of one write, which are read with awaits.
/// </summary>
/// <remarks>
/// <see cref="ProcessFlowEdit.Apply"/> asks for a retained fact at the moment a rule needs it and cannot wait for the
/// storage. A fact that was not read yet ends that run of the rules. It is read and the rules run again from the start,
/// until they have every fact they ask for. The rules only compute, so a run that ends early leaves nothing behind, and
/// the storage answers the same questions in the same order as when the rules read it themselves. An instance belongs
/// to one attempt of a write. Not safe for concurrent use.
/// </remarks>
/// <param name="reader">The port of the write.</param>
/// <param name="workspaceId">The workspace of the edited flow.</param>
/// <param name="domainId">The domain of the edited flow.</param>
/// <param name="editedFlowId">The edited flow, the only flow whose retired steps are read.</param>
internal sealed class RetainedFlowFacts(IDesignerProcessReader reader, Guid workspaceId, string domainId, Guid editedFlowId)
{
    private readonly Dictionary<Guid, ProcessFlow?> _flows = [];
    private readonly Dictionary<Guid, bool> _usedAsRoot = [];
    private readonly Dictionary<Guid, FlowContents> _contents = [];
    private readonly Dictionary<Guid, ProcessStep?> _steps = [];

    /// <summary>
    /// Applies the edit to the retained structure, reading each fact the rules ask for once.
    /// </summary>
    /// <param name="edit">The structural edit to validate.</param>
    /// <param name="cancellationToken">Ends the reads.</param>
    /// <returns>The revision the rules admit.</returns>
    /// <exception cref="FlowConflictException">The retained structure differs from the one the author saw.</exception>
    /// <exception cref="DefinitionRuleException">The edit breaks a rule of the flow structure.</exception>
    internal async Task<FlowRevision> ApplyAsync(ProcessFlowEdit edit, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                return edit.Apply(
                    id => Read(_flows, id, token => reader.FindFlowAsync(workspaceId, domainId, id, token)),
                    id => Read(_usedAsRoot, id, token => reader.UsesRootAsync(workspaceId, domainId, id, token)),
                    id => Read(_contents, id, token => ContentsAsync(id, token)),
                    id => Read(_steps, id, token => reader.FindStepAsync(workspaceId, id, token)));
            }
            catch (FactNotReadException missing)
            {
                await missing.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<FlowContents> ContentsAsync(Guid flowId, CancellationToken cancellationToken)
    {
        ProcessStep[] steps = await reader.StepsAsync(workspaceId, domainId, [flowId], includeRetired: flowId == editedFlowId, cancellationToken)
            .ConfigureAwait(false);
        return new(steps, await reader.ChildFlowsAsync(workspaceId, domainId, [flowId], cancellationToken).ConfigureAwait(false));
    }

    private static T Read<T>(Dictionary<Guid, T> facts, Guid id, Func<CancellationToken, Task<T>> read) =>
        facts.TryGetValue(id, out T? fact)
            ? fact
            : throw new FactNotReadException(async cancellationToken => facts[id] = await read(cancellationToken).ConfigureAwait(false));

    // Ends a run of the rules at the first fact that was not read yet, and carries the read that supplies it.
    private sealed class FactNotReadException(Func<CancellationToken, Task> read) : Exception
    {
        internal Task ReadAsync(CancellationToken cancellationToken) => read(cancellationToken);
    }
}
