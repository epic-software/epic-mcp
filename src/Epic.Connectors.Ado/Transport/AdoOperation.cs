namespace Epic.Connectors.Ado.Transport;

/// <summary>
/// Names one connector operation and says whether it changes anything at Azure DevOps.
/// </summary>
/// <param name="Name">The name diagnostics report for the operation.</param>
/// <param name="IsWrite">
/// <see langword="true"/> when the operation sends a write. A failure of such an operation may leave the write
/// in doubt; a failure of a read never does.
/// </param>
internal readonly record struct AdoOperation(string Name, bool IsWrite)
{
    /// <summary>
    /// Describes an operation that only reads.
    /// </summary>
    internal static AdoOperation Read(string name) => new(name, IsWrite: false);

    /// <summary>
    /// Describes an operation that sends a write.
    /// </summary>
    internal static AdoOperation Write(string name) => new(name, IsWrite: true);
}
