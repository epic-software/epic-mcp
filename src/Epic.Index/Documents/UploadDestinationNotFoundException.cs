namespace Epic.Index;

/// <summary>
/// A scoped upload destination is unavailable after the store has ruled out a committed replay.
/// </summary>
/// <param name="message">The caller-readable description of the unavailable destination.</param>
public sealed class UploadDestinationNotFoundException(string message) : IndexNotFoundException(message);
