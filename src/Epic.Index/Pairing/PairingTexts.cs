using System.Globalization;

namespace Epic.Index.Pairing;

/// <summary>
/// Holds the sentences that a comparison, a fetch and a publish give a person: why an operation is refused, what
/// clashes, and why a thing was left.
/// </summary>
/// <remarks>
/// A reason and a note are one sentence each. They name no tool and no argument, because a model reads them in a
/// receipt and a person reads them in the view.
/// </remarks>
internal static class PairingTexts
{
    /// <summary>
    /// What every operation is told on an installation that is not connected to a host.
    /// </summary>
    internal const string NotConnected =
        "This installation is not connected to a host, so an index is in one place only: there is nothing to compare, to fetch or to publish.";

    /// <summary>
    /// What a fetch is told that asks for the version of the host without naming a dossier.
    /// </summary>
    internal const string TakeHostNeedsADossier =
        "Taking the version of the host is a choice for one dossier. Give the address of that dossier.";

    /// <summary>
    /// What a plan is told that asks to publish the local version without naming a dossier.
    /// </summary>
    internal const string PublishMineNeedsADossier =
        "Publishing your own version is a choice for one dossier. Give the address of that dossier.";

    /// <summary>
    /// What a caller is told when neither place holds the index.
    /// </summary>
    internal const string NoIndexAnywhere = "Neither this PC nor the host has an index with this key in this workspace.";

    /// <summary>
    /// What a fetch is told when the host does not hold the index.
    /// </summary>
    internal const string NoIndexOnTheHost = "The host has no index with this key in this workspace, so there is nothing to fetch.";

    /// <summary>
    /// What a plan is told when this PC does not hold the index.
    /// </summary>
    internal const string NoIndexOnThisPc =
        "This PC has no index with this key in this workspace, so there is nothing to publish. Fetch it first, or create it here.";

    /// <summary>
    /// What a caller is told when neither place holds the dossier.
    /// </summary>
    internal const string NoDossierAnywhere = "Neither this PC nor the host has this dossier in the index.";

    /// <summary>
    /// What a fetch is told when the host does not hold the dossier.
    /// </summary>
    internal const string NoDossierOnTheHost = "The host does not have this dossier in the index, so there is nothing to fetch.";

    /// <summary>
    /// What a plan is told when this PC does not hold the dossier.
    /// </summary>
    internal const string NoDossierOnThisPc = "This PC does not have this dossier in the index, so there is nothing to publish.";

    /// <summary>
    /// Why a dossier that changed in both places is left when the person has not chosen for it.
    /// </summary>
    internal const string ChangedInBoth =
        "It changed on this PC and on the host and nothing merges, so choose for this one dossier: take the version of the host, or publish yours.";

    /// <summary>
    /// Why a clash is left when the comparison gave it no note of its own.
    /// </summary>
    internal const string Clashes = "It clashes with what the other place holds.";

    /// <summary>
    /// Why a publish leaves a document that the host would refuse for its size.
    /// </summary>
    internal const string TooLargeForTheHost = "It is larger than the host takes.";

    /// <summary>
    /// Why a publish leaves a dossier that has a newer revision on the host.
    /// </summary>
    internal const string HostIsAhead = "The host has a newer revision of it, so fetch it first.";

    /// <summary>
    /// Why a plan leaves everything when the host has no workspace for the index.
    /// </summary>
    internal const string NoWorkspaceOnTheHost = "The host has no workspace with this ID, so nothing can be published there.";

    /// <summary>
    /// The transfer reports the cause separately. Advice for one request could contradict earlier completed steps.
    /// </summary>
    internal const string StepFailed = "The transfer failed at this step.";

    /// <summary>
    /// Why a step is left that a run did not reach, or did not get leave to send.
    /// </summary>
    internal const string RunStopped = "The run stopped before this step.";

    /// <summary>
    /// What is known of a step that was sent and whose answer was lost. What the storage itself said is the failure that
    /// stopped the run.
    /// </summary>
    internal const string AnswerLost =
        "It was sent and the answer was lost, so it may or may not be stored: compare the two places again to find out.";

    /// <summary>
    /// Why a publish leaves a dossier whose newest local revision is not the one the plan names.
    /// </summary>
    internal const string ChangedSinceComparison = "It changed on this PC since the comparison, so compare again.";

    /// <summary>
    /// Why a fetch leaves a dossier whose newest revision on the host is not the one that was compared.
    /// </summary>
    internal const string ChangedOnTheHostSinceComparison = "It changed on the host since the comparison, so fetch it again.";

    /// <summary>
    /// Why a fetch left an original that disagrees with a pinned dossier.
    /// </summary>
    internal const string DifferentSource = "The original differs from the source saved with the dossier. Fetch it again.";

    /// <summary>
    /// Why a document clashes that both places list with one size and whose original did not come with that size.
    /// </summary>
    internal const string NotReadWhole =
        "Its original could not be read whole, so nothing shows that this PC and the host hold the same content under this document ID.";

    /// <summary>
    /// Why a publish leaves what follows an index that the host did not take.
    /// </summary>
    internal const string IndexNotMadeOnTheHost = "The index could not be made on the host, so nothing of it was sent.";

    /// <summary>
    /// Why a fetch leaves what follows an index that this PC did not take.
    /// </summary>
    internal const string IndexNotMadeOnThisPc = "The index could not be made on this PC, so nothing of it was fetched.";

    /// <summary>
    /// Says that a fetch needs a workspace on this PC with the ID of the workspace on the host.
    /// </summary>
    /// <param name="workspaceId">The ID of the workspace on the host.</param>
    /// <returns>The refusal.</returns>
    internal static string JoinTheWorkspaceFirst(Guid workspaceId) =>
        $"This PC has no workspace with the ID {workspaceId:D}. Join the workspace of the host on this PC first, then fetch again.";

    /// <summary>
    /// Says why a document is left whose folder was left.
    /// </summary>
    /// <param name="folder">The name of the folder.</param>
    /// <returns>The reason.</returns>
    internal static string FolderLeft(string folder) => $"Its folder {folder} was left.";

    /// <summary>
    /// Says why a dossier is left that names a source that was left.
    /// </summary>
    /// <param name="fileNames">The filenames of the sources that were left.</param>
    /// <returns>The reason.</returns>
    internal static string NamesLeftSources(IEnumerable<string> fileNames) =>
        $"It names a source that was left: {string.Join(", ", fileNames)}.";

    /// <summary>
    /// Says why a fetch leaves a document whose original came with another size than the host lists.
    /// </summary>
    /// <param name="listed">The size that the host lists, in bytes.</param>
    /// <param name="received">The size of what arrived, in bytes.</param>
    /// <returns>The reason.</returns>
    internal static string NotArrivedWhole(long listed, long received) => string.Create(CultureInfo.InvariantCulture,
        $"The host lists {listed} bytes for it and sent {received}, so it did not arrive whole and was not stored: fetch it again.");

    /// <summary>
    /// Notes that one document ID holds content of two sizes.
    /// </summary>
    /// <param name="localSize">The size on this PC, in bytes.</param>
    /// <param name="hostSize">The size on the host, in bytes.</param>
    /// <returns>The note.</returns>
    internal static string TwoSizes(long localSize, long hostSize) => string.Create(CultureInfo.InvariantCulture,
        $"This PC and the host hold different content under this document ID: {localSize} bytes here and {hostSize} bytes on the host.");

    /// <summary>
    /// Notes that one document ID holds two contents of one size.
    /// </summary>
    /// <param name="size">The size in both places, in bytes.</param>
    /// <returns>The note.</returns>
    internal static string TwoContents(long size) => string.Create(CultureInfo.InvariantCulture,
        $"This PC and the host hold different content under this document ID, of {size} bytes in both places.");

    /// <summary>
    /// Notes that the host has another document with the folder and the filename of a local document.
    /// </summary>
    /// <param name="fileName">The filename both documents have.</param>
    /// <param name="folder">The name of the folder both documents are in.</param>
    /// <param name="otherId">The ID of the document on the host.</param>
    /// <returns>The note.</returns>
    internal static string NameTakenOnTheHost(string fileName, string folder, string otherId) =>
        $"The host has another document named {fileName} in folder {folder}, under the ID {otherId}.";

    /// <summary>
    /// Notes that this PC has another document with the folder and the filename of a document on the host.
    /// </summary>
    /// <param name="fileName">The filename both documents have.</param>
    /// <param name="folder">The name of the folder both documents are in.</param>
    /// <param name="otherId">The ID of the document on this PC.</param>
    /// <returns>The note.</returns>
    internal static string NameTakenOnThisPc(string fileName, string folder, string otherId) =>
        $"This PC has another document named {fileName} in folder {folder}, under the ID {otherId}.";
}
