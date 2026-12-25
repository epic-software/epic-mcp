using TUnit.Core.Interfaces;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Limits how many tests of the evidence rules run at once. Each prepares a database of its own, and all of them starting
/// together would take the time that tests of concurrent database preparation have.
/// </summary>
public sealed class EvidenceHostLimit : IParallelLimit
{
    /// <inheritdoc/>
    public int Limit => 4;
}
