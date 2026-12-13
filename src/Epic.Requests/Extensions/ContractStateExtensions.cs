namespace Epic.Requests;

/// <summary>
/// Extends <see cref="ContractState"/> with the name of each state of a contract version.
/// </summary>
public static class ContractStateExtensions
{
    /// <summary>
    /// Gets the name of a state as the list of request types carries it.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns>The name in lower case, such as <c>deprecated</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is not a known state.</exception>
    public static string Name(this ContractState state) => state switch
    {
        ContractState.Supported => "supported",
        ContractState.Deprecated => "deprecated",
        ContractState.Retired => "retired",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}
