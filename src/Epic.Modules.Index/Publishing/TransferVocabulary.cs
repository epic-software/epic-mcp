namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Names one of the two runs that carry an index between this PC and the host, with the words a receipt uses for it.
/// </summary>
/// <remarks>
/// A fetch and a publish answer with the same kind of receipt. What differs is the name of the request type, the word
/// for a thing that the run stored and what a caller does next, and all of it is held here so that no other place
/// spells it.
/// </remarks>
/// <param name="Type">Name of the request type that a receipt of the run carries.</param>
/// <param name="Done">What the kind of an effect calls a thing that the run stored, in lower case.</param>
/// <param name="Did">The same word as a sentence starts with it.</param>
/// <param name="AfterStop">
/// What a caller does after a run that stopped before its end and stored something, or may have, in one sentence.
/// </param>
/// <param name="AfterWait">
/// What a caller does after a run that stored nothing and can be sent later as it is, in one sentence.
/// </param>
/// <param name="AfterLeft">What a caller does after a run that left something as it is, in one sentence.</param>
internal sealed record TransferVocabulary(string Type, string Done, string Did, string AfterStop, string AfterWait, string AfterLeft)
{
    /// <summary>
    /// The version of the receipt of either run.
    /// </summary>
    internal const int Version = 1;

    /// <summary>
    /// Gets the run that brings what is only on the host into the copy on this PC.
    /// </summary>
    internal static TransferVocabulary Fetch { get; } = new("index.fetch", "fetched", "Fetched",
        "Call " + IndexPublishTools.FetchName + " again: what this PC holds already is not fetched twice.",
        "Call " + IndexPublishTools.FetchName + " later with the same arguments: nothing was fetched.",
        "Read why each thing was left; for one dossier that changed in both places, " + IndexPublishTools.FetchName +
        " with its address and takeHost saves the version of the host as the next local revision.");

    /// <summary>
    /// Gets the run that sends local changes to the host.
    /// </summary>
    internal static TransferVocabulary Publish { get; } = new("index.publish", "sent", "Sent",
        "Run " + IndexPublishTools.PreviewName + " again to see what is still to send.",
        "Call " + IndexPublishTools.PublishName + " later with the same plan: nothing was sent, and the plan holds until either place changes.",
        "Read why each thing was left; where the host is ahead, run " + IndexPublishTools.FetchName + " first and then " +
        IndexPublishTools.PreviewName + " again.");
}
