using System.Text;
using Epic.Index;
using Epic.Modules.Index;
using Epic.Modules.Index.Pairing;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Sets up this PC and a host as two places in memory, with the pairing over them as a connected installation
/// composes it.
/// </summary>
/// <remarks>
/// Both places have the workspace. Each holds the index unless the test says otherwise, and nothing else: a test
/// stores what its case needs.
/// </remarks>
internal sealed class PairedPlaces
{
    /// <summary>
    /// The workspace that both places have.
    /// </summary>
    internal static readonly Guid Workspace = new("5f1c2c1e-8b0a-4f43-9f55-0f6b9d2f7a10");

    /// <summary>
    /// The index that the tests pair.
    /// </summary>
    internal static readonly IndexDestination Index = new(Workspace, "designs");

    /// <summary>
    /// Creates the two places.
    /// </summary>
    /// <param name="onThisPc">Whether this PC holds the index.</param>
    /// <param name="onTheHost">Whether the host holds the index.</param>
    internal PairedPlaces(bool onThisPc = true, bool onTheHost = true)
    {
        ThisPc.HasWorkspace(Workspace);
        Host.HasWorkspace(Workspace);
        if (onThisPc)
        {
            ThisPc.HasIndex(Index);
        }

        if (onTheHost)
        {
            Host.HasIndex(Index);
        }

        Pairing = new IndexPairing(new IndexStorages(ThisPc.Operations, Host.Operations));
    }

    /// <summary>
    /// Gets the local storage.
    /// </summary>
    internal InMemoryPlace ThisPc { get; } = new();

    /// <summary>
    /// Gets the storage of the host.
    /// </summary>
    internal InMemoryPlace Host { get; } = new();

    /// <summary>
    /// Gets the pairing over the two places.
    /// </summary>
    internal IIndexPairing Pairing { get; }

    /// <summary>
    /// Writes the bytes of a document.
    /// </summary>
    /// <param name="text">The Markdown text.</param>
    /// <returns>The text as UTF-8.</returns>
    internal static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>
    /// Writes a draft of a dossier whose main page says which revision it is, so that two revisions differ in content.
    /// </summary>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <param name="revisionId">The ID of the revision.</param>
    /// <param name="follows">The revision it follows, or <see langword="null"/> for the first.</param>
    /// <param name="title">The title of the dossier.</param>
    /// <param name="sources">The IDs of the documents it names as sources.</param>
    /// <returns>The draft.</returns>
    internal static DossierDraft Draft(Guid dossierId, Guid revisionId, Guid? follows, string title = "Hosted MCP", params string[] sources) =>
        new(dossierId, revisionId, follows, title, "How a host serves a model.", "A host offers dossiers.",
            new(MainPageOf(dossierId), "Overview", $"Written as revision {revisionId:D}."), [], sources);

    /// <summary>
    /// Stores the same document in both places.
    /// </summary>
    /// <param name="documentId">The ID of the document.</param>
    /// <param name="folder">The name of its folder.</param>
    /// <param name="fileName">Its filename.</param>
    /// <param name="text">Its Markdown text.</param>
    internal void BothHaveDocument(string documentId, string folder, string fileName, string text)
    {
        ThisPc.HasDocument(Index, documentId, folder, fileName, Bytes(text));
        Host.HasDocument(Index, documentId, folder, fileName, Bytes(text));
    }

    /// <summary>
    /// Saves the same revision of a dossier in both places.
    /// </summary>
    /// <param name="draft">The draft with its revision ID and the revision it follows.</param>
    internal void BothHaveRevision(DossierDraft draft)
    {
        ThisPc.HasRevision(Index, draft);
        Host.HasRevision(Index, draft);
    }

    /// <summary>
    /// Finds the one thing of a comparison with a kind and a name.
    /// </summary>
    /// <param name="comparison">The comparison.</param>
    /// <param name="kind">The kind of the thing.</param>
    /// <param name="name">The name of the thing.</param>
    /// <returns>The thing.</returns>
    internal static PairedThing Thing(IndexComparison comparison, PairedKind kind, string name) =>
        comparison.Things.Single(thing => thing.Kind == kind && thing.Name == name);

    /// <summary>
    /// Finds the one step with a kind and a name.
    /// </summary>
    /// <param name="steps">The steps of a run or of a plan.</param>
    /// <param name="kind">The kind of the thing.</param>
    /// <param name="name">The name of the thing.</param>
    /// <returns>The step.</returns>
    internal static TransferStep Step(IEnumerable<TransferStep> steps, PairedKind kind, string name) =>
        steps.Single(step => step.Kind == kind && step.Name == name);

    // A page belongs to one dossier and keeps its ID across the revisions of that dossier.
    private static Guid MainPageOf(Guid dossierId)
    {
        byte[] bytes = dossierId.ToByteArray();
        bytes[15] ^= 0xFF;
        return new(bytes);
    }
}
