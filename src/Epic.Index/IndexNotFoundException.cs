namespace Epic.Index;

/// <summary>
/// Signals that the addressed workspace, index, document, dossier revision or summary request does not exist in the selected scope.
/// </summary>
/// <remarks>
/// Raised by the storage adapters behind the Index ports, which alone know what the selected scope holds and
/// what the host may serve. A workspace outside the operator's limit is reported the same way as an unknown
/// one, so the failure never confirms that hidden data exists. An identity that a request only refers to,
/// such as a cited document in a dossier draft, breaks a rule of that request and stays an
/// <see cref="Epic.Index.Domain.IndexRuleException"/>.
/// </remarks>
/// <param name="message">Caller-readable statement of what could not be found.</param>
public sealed class IndexNotFoundException(string message) : Exception(message);
