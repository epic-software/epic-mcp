using Epic.Designer.Contracts;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Reads back what a request stored on the host.
/// </summary>
internal static class DesignerReadBack
{
    /// <summary>
    /// Reads a stored thing. A failure of the read does not say that nothing was stored, so it is reported as an unknown
    /// outcome that repeating the call settles.
    /// </summary>
    /// <typeparam name="T">What the read answers.</typeparam>
    /// <param name="stored">What the host stored, as the start of a sentence, such as "The host recorded the assessment".</param>
    /// <param name="read">The read.</param>
    /// <returns>What the read answered.</returns>
    /// <exception cref="DesignerStorageException">The read failed.</exception>
    internal static async Task<T> AfterAsync<T>(string stored, Func<Task<T>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception error) when (error is DesignerStorageException or DesignerNotFoundException or DesignerValidationException
            or DesignerConflictException)
        {
            throw Unread(stored, error);
        }
    }

    /// <summary>
    /// Builds the failure of a call whose write was stored and whose result could not be read.
    /// </summary>
    /// <param name="stored">What the host stored, as the start of a sentence.</param>
    /// <param name="cause">What the read failed with, or <see langword="null"/> when the receipt did not name what it stored.</param>
    /// <returns>The failure.</returns>
    internal static DesignerStorageException Unread(string stored, Exception? cause = null) => new(
        stored + ", but it could not be read back. Make the same call again to read it, with the same update ID for an assessment. Nothing is stored twice.",
        outcomeUnknown: true, cause);
}
