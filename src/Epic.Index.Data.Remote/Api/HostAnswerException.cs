namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// Describes an answer of the host for the log of local Epic. The text holds a status code or the name of an expected
/// form, and never text from the answer.
/// </summary>
internal sealed class HostAnswerException(string message) : Exception(message);
