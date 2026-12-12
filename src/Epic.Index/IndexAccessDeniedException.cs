namespace Epic.Index;

/// <summary>
/// Reports that whoever keeps the Index data refused the operation for the person who asked: the person has to sign
/// in first, or is not allowed to do this. Nothing was read or stored.
/// </summary>
/// <remarks>
/// Local storage never raises it. In standalone mode the permission check of the tool layer decides who may do what.
/// </remarks>
/// <param name="message">What the person is told. It says who refused, so nobody looks for the cause in local settings.</param>
/// <param name="innerException">The failure behind it, if any.</param>
public sealed class IndexAccessDeniedException(string message, Exception? innerException = null) : Exception(message, innerException);
