using Epic.Index;
using Epic.Index.Pairing;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Holds the one index that the tests of a fetch and a publish speak of, with the steps and the plan over it.
/// </summary>
internal static class TransferSamples
{
    /// <summary>
    /// Key of the index within its workspace.
    /// </summary>
    internal const string ShortKey = "arch";

    /// <summary>
    /// ID of the document that differs between the two places.
    /// </summary>
    internal const string Document = "a1b2c3d4";

    /// <summary>
    /// ID of a second document.
    /// </summary>
    internal const string OtherDocument = "e5f6a7b8";

    /// <summary>
    /// Why a dossier is left that changed in both places.
    /// </summary>
    internal const string ChangedInBoth = "The dossier changed on this PC and on the host.";

    /// <summary>
    /// ID of the workspace that owns the index, in both places.
    /// </summary>
    internal static readonly Guid Workspace = new("71000000-0000-0000-0000-000000000001");

    /// <summary>
    /// ID of the dossier of the index.
    /// </summary>
    internal static readonly Guid Dossier = new("72000000-0000-0000-0000-000000000002");

    /// <summary>
    /// The newest revision of the dossier in the place that a run goes to, before the run.
    /// </summary>
    internal static readonly Guid Earlier = new("73000000-0000-0000-0000-000000000003");

    /// <summary>
    /// The newest revision of the dossier in the place that a run comes from.
    /// </summary>
    internal static readonly Guid Newest = new("74000000-0000-0000-0000-000000000004");

    /// <summary>
    /// The digest of the comparison as long as neither place changes.
    /// </summary>
    internal static readonly string Digest = new('A', 64);

    /// <summary>
    /// Gets the index as the pairing takes it.
    /// </summary>
    internal static IndexDestination Destination { get; } = new(Workspace, ShortKey);

    /// <summary>
    /// Gets the address of the index.
    /// </summary>
    internal static string IndexAddressText { get; } = IndexAddress.OfIndex(Workspace, ShortKey);

    /// <summary>
    /// Gets the address of the dossier.
    /// </summary>
    internal static string DossierAddressText { get; } = IndexAddress.OfDossier(Workspace, ShortKey, Dossier);

    /// <summary>
    /// Gets what a publish of the sample index would send: a folder, a document and a newer revision of the dossier.
    /// </summary>
    internal static IReadOnlyList<TransferStep> WouldSend { get; } = [OfFolder(), OfDocument(), OfDossier()];

    /// <summary>
    /// Gets a document that a publish of the sample index would leave.
    /// </summary>
    internal static TransferStep LeftDocument { get; } =
        new(PairedKind.Document, OtherDocument, "adr-0043.md", TransferFate.Left, "The host holds another document with that filename in that folder.")
        {
            Folder = "Decisions"
        };

    /// <summary>
    /// Names what happened to the index itself.
    /// </summary>
    /// <param name="fate">What the run did with it.</param>
    /// <returns>The step.</returns>
    internal static TransferStep OfIndex(TransferFate fate = TransferFate.Done) => new(PairedKind.Index, ShortKey, "Architecture", fate);

    /// <summary>
    /// Names what happened to the folder.
    /// </summary>
    /// <param name="fate">What the run did with it.</param>
    /// <returns>The step.</returns>
    internal static TransferStep OfFolder(TransferFate fate = TransferFate.Done) => new(PairedKind.Folder, "Decisions", "Decisions", fate);

    /// <summary>
    /// Names what happened to the document.
    /// </summary>
    /// <param name="fate">What the run did with it.</param>
    /// <param name="id">ID of the document.</param>
    /// <returns>The step.</returns>
    internal static TransferStep OfDocument(TransferFate fate = TransferFate.Done, string id = Document) =>
        new(PairedKind.Document, id, "adr-0042.md", fate) { Folder = "Decisions" };

    /// <summary>
    /// Names the dossier as a run that stores its newest revision.
    /// </summary>
    /// <returns>The step.</returns>
    internal static TransferStep OfDossier() =>
        new(PairedKind.Dossier, Dossier.ToString("D"), "Payment architecture", TransferFate.Done, null, Earlier, Newest);

    /// <summary>
    /// Names the dossier as a run that left it, because it changed in both places.
    /// </summary>
    /// <returns>The step.</returns>
    internal static TransferStep OfLeftDossier() =>
        new(PairedKind.Dossier, Dossier.ToString("D"), "Payment architecture", TransferFate.Left, ChangedInBoth, Earlier);

    /// <summary>
    /// Compares the sample index.
    /// </summary>
    /// <param name="onThisPc">Whether this PC holds the index.</param>
    /// <param name="dossierId">The one dossier that was compared.</param>
    /// <returns>The comparison.</returns>
    internal static IndexComparison Compare(bool onThisPc = true, Guid? dossierId = null) => new(Destination, dossierId, onThisPc, OnTheHost: true,
        WorkspaceOnThisPc: true, WorkspaceOnTheHost: true,
    [
        new(PairedKind.Index, ShortKey, "Architecture", onThisPc ? PairedState.Same : PairedState.OnlyOnHost),
        new(PairedKind.Document, OtherDocument, "adr-0043.md", onThisPc ? PairedState.Clash : PairedState.OnlyOnHost, Folder: "Decisions",
            Note: onThisPc ? "The host holds another document with that filename in that folder." : null)
        {
            ClashKey = onThisPc ? OtherDocument : null
        },
        new(PairedKind.Dossier, Dossier.ToString("D"), "Payment architecture", onThisPc ? PairedState.LocalAhead : PairedState.OnlyOnHost,
            onThisPc ? Newest : null, Earlier)
    ]);

    /// <summary>
    /// Plans a publish of the sample index.
    /// </summary>
    /// <param name="wouldSend">What it would send; <see cref="WouldSend"/> when not given.</param>
    /// <param name="wouldLeave">What it would leave; <see cref="LeftDocument"/> when not given.</param>
    /// <param name="digest">The digest of the comparison; <see cref="Digest"/> when not given.</param>
    /// <param name="dossierId">The one dossier to publish.</param>
    /// <param name="publishMine">Whether the local version of that dossier goes to the host.</param>
    /// <returns>The plan.</returns>
    internal static PublishPlan Plan(IReadOnlyList<TransferStep>? wouldSend = null, IReadOnlyList<TransferStep>? wouldLeave = null,
        string? digest = null, Guid? dossierId = null, bool publishMine = false) =>
        new(Destination, dossierId, publishMine, digest ?? Digest, wouldSend ?? WouldSend, wouldLeave ?? [LeftDocument], Compare(dossierId: dossierId));

    /// <summary>
    /// A replay needs evidence of the original effects even if a different plan is now current.
    /// </summary>
    internal static PublishPlan AfterPublish()
    {
        PublishPlan plan = Plan([], digest: new string('B', 64));
        PairedThing[] things =
        [
            .. plan.Comparison.Things.Where(thing => thing.Kind != PairedKind.Dossier),
            new(PairedKind.Folder, "Decisions", "Decisions", PairedState.Same),
            new(PairedKind.Document, Document, "adr-0042.md", PairedState.Same, Folder: "Decisions"),
            new(PairedKind.Dossier, Dossier.ToString("D"), "Payment architecture", PairedState.Same, Newest, Newest)
        ];
        return plan with { Comparison = plan.Comparison with { Things = things } };
    }

    /// <summary>
    /// Reports a run over the sample index.
    /// </summary>
    /// <param name="steps">Every thing and what happened to it.</param>
    /// <param name="stopped">What stopped the run, or <see langword="null"/>.</param>
    /// <returns>The report of the run.</returns>
    internal static IndexTransfer Run(IReadOnlyList<TransferStep> steps, Exception? stopped = null) => new(Destination, null, steps, stopped);
}
