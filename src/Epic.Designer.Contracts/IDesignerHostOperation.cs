namespace Epic.Designer.Contracts;

/// <summary>
/// Holds the requests that one operation of a connected PC sends to its host to one sign-in.
/// </summary>
/// <remarks>
/// An operation can read the host, read a provider and write to the host, which lasts long enough for somebody to sign in
/// again on the PC. Its later requests are then not sent: the new person started nothing.
/// </remarks>
public interface IDesignerHostOperation
{
    /// <summary>
    /// Starts an operation, unless the caller runs inside one.
    /// </summary>
    /// <returns>What ends the operation when it is disposed, or null inside another operation.</returns>
    IDisposable? Begin();
}
