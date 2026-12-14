namespace Epic.Index;

/// <summary>
/// Carries the text of one kept publish receipt and the storage revision that distinguishes it from later runs.
/// </summary>
/// <param name="Text">The receipt in the form the caller gave it.</param>
/// <param name="Revision">An opaque value the caller can pass back to invalidate this observation.</param>
public sealed record IndexPublishReceipt(string Text, string Revision);
