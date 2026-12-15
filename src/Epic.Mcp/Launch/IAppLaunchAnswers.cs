namespace Epic.Mcp.Launch;

/// <summary>
/// Gives the answers to the reads that a view of the Epic app makes first when it opens.
/// </summary>
/// <remarks>
/// <para>
/// Some clients display the app and refuse every tool call the app makes itself. The tool that opens the app is
/// called by the model, so its result does reach the app. The module that owns a view knows what the view reads
/// first, and gives those reads and their answers here. The tool that opens the app carries them in its result, and
/// the app uses them where it cannot ask itself.
/// </para>
/// <para>
/// An answer is the result of the tool the view would have called, with the arguments the view would have sent, so
/// the view reads it as it reads the result of its own call. A source answers with reads only and changes nothing.
/// </para>
/// </remarks>
public interface IAppLaunchAnswers
{
    /// <summary>
    /// Gets the identifier of the view whose first reads this source answers, as the launch names the view.
    /// </summary>
    string View { get; }

    /// <summary>
    /// Makes the reads of the opening view and gives each with its answer as soon as it has it.
    /// </summary>
    /// <remarks>
    /// A read that fails as a tool call fails is an answer too: the view then shows what it would show after its own
    /// call. The caller's permissions apply as they do to the tools themselves. The launch waits for the answers for
    /// a limited time and then opens with those it has, so a source gives first what the view reads first.
    /// </remarks>
    /// <param name="workspaceId">The workspace that the launch selected, or <see langword="null"/> when it selected none.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The reads in the order they were made. Empty when the view reads nothing first.</returns>
    /// <exception cref="OperationCanceledException">The cancellation is observed.</exception>
    IAsyncEnumerable<AppLaunchAnswer> ReadAsync(Guid? workspaceId, CancellationToken cancellationToken);
}
