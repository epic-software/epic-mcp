using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Requests;
using Epic.Requests;

namespace Epic.Modules.Index.Requests;

/// <summary>
/// Builds the registry of the request types of Index for one kind of installation, with the text a model reads
/// about each type.
/// </summary>
/// <remarks>
/// The request types come from the application layer, which holds no text for a model. The text is written here,
/// next to the tools, because it depends on the kind of installation: a request to a PC stores what it adds on
/// that PC. Each version of a request type has a text of its own, because its example has the input of that
/// version. A version without text here stops the composition of the module.
/// <para>
/// The text of a field states the rules and the bounds that the domain holds the value to. The schema of a contract
/// states types only, and a refusal names the field and sends the caller to this text.
/// </para>
/// </remarks>
internal static class IndexRequestCatalog
{
    private const string ExampleWorkspace = "9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902";

    // Windows keeps these names for itself, with and without an extension, so no file or folder of an index has one.
    private const string DeviceName = "Windows device name such as con";

    /// <summary>
    /// Gets the text of each version of each request type of Index, by the name and the version of the type.
    /// </summary>
    internal static IReadOnlyDictionary<(string Type, int Version), RequestText> Texts { get; } = new Dictionary<(string Type, int Version), RequestText>
    {
        [(CreateIndexRequest.TypeName, 1)] = new(
            Phrase: "create an index",
            Summary: "Starts a knowledge index in a workspace.",
            Does: "Starts a knowledge index in a workspace on this PC. Refused when the workspace already has an index with that key.",
            Target: "Address of the workspace.",
            Example: new(new("5d0c2a4e-8f1b-4c7a-9e63-2b7f0a1c9d44"), IndexAddress.OfWorkspace(new(ExampleWorkspace)),
                new CreateIndexInput("arch", "Architecture decisions")))
        {
            Fields = new Dictionary<string, string>
            {
                ["shortKey"] = "1 to 20 of a-z, 0-9 and hyphen, and no " + DeviceName + ". It cannot change later.",
                ["title"] = $"Not blank, at most {KnowledgeIndex.MaximumTitleLength} characters.",
                ["description"] = $"At most {KnowledgeIndex.MaximumDescriptionLength} characters."
            }
        },
        [(AddDocumentRequest.TypeName, 1)] = new(
            Phrase: "add a document",
            Summary: "Stores one Markdown document in an index. Makes the folder when it is missing.",
            Does: "Stores one Markdown document in an index on this PC. Makes the folder when the index has none with that name. " +
                "A document never changes after it is stored.",
            Target: "Address of the index.",
            Example: new(new("0b6f3c1d-2a57-4e0a-b1c8-6d2f9e4a7c10"), IndexAddress.OfIndex(new(ExampleWorkspace), "arch"),
                new AddDocumentInput("Decisions", "adr-0042.md", "# ADR 42\n\nThe gateway times out after 45 seconds.", "ADR 42")))
        {
            Fields = new Dictionary<string, string>
            {
                ["folder"] = $"Name of at most {Folder.MaximumNameLength} characters, without < > : \" / \\ | ? * and control characters, " +
                    "no space at either end, no period at the end, and no " + DeviceName + ". Case does not tell two names apart; Unicode form does.",
                ["fileName"] = "As folder, ends in .md, and is unused in the folder.",
                ["content"] = "The Markdown, at most 10 MiB.",
                ["title"] = $"Not blank, at most {MarkdownDocument.MaximumTitleLength} characters. Omit to use the filename without .md.",
                ["description"] = $"At most {MarkdownDocument.MaximumDescriptionLength} characters."
            }
        }
    };

    /// <summary>
    /// Builds the registry for a kind of installation.
    /// </summary>
    /// <param name="kind">The kind of installation that the module is composed in.</param>
    /// <returns>
    /// The request types that the kind offers, with their contracts. A shared host offers none of them yet, so its
    /// registry is empty: its list of request types is empty and every request is refused as an unknown type.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// A request type of Index has no text here, its text does not fit it, or it does not complete in one commit.
    /// </exception>
    internal static RequestRegistry<IndexRequestOperations> Create(InstallationKind kind) => Create(kind, IndexRequestTypes.All, Texts);

    /// <summary>
    /// Builds the registry for a kind of installation from request types and their texts.
    /// </summary>
    /// <param name="kind">The kind of installation that the module is composed in.</param>
    /// <param name="types">Every version of every request type that is served, in the order a caller reads them.</param>
    /// <param name="texts">The text of each version, by the name and the version of the type.</param>
    /// <returns>The request types that the kind offers, with their contracts.</returns>
    /// <exception cref="InvalidOperationException">
    /// A version has no text, its text does not fit it, or it does not complete in one commit.
    /// </exception>
    internal static RequestRegistry<IndexRequestOperations> Create(InstallationKind kind, IEnumerable<RequestType<IndexRequestOperations>> types,
        IReadOnlyDictionary<(string Type, int Version), RequestText> texts) =>
        new(IndexRequestTypes.Module, kind, types.Select(type => new RequestRegistration<IndexRequestOperations>(InOneCommit(type), TextOf(type, texts))));

    // The hints of index_change say that a repeat is safe and that nothing is destroyed. They rest on one commit for each request.
    private static RequestType<IndexRequestOperations> InOneCommit(RequestType<IndexRequestOperations> type) =>
        type.Completion == RequestCompletion.InOneCommit
            ? type
            : throw new InvalidOperationException($"The request type '{type.Name}' does not complete in one commit, so index_change cannot take it.");

    private static RequestText TextOf(RequestType<IndexRequestOperations> type, IReadOnlyDictionary<(string Type, int Version), RequestText> texts) =>
        texts.TryGetValue((type.Name, type.Version), out RequestText? text)
            ? text
            : throw new InvalidOperationException($"Version {type.Version} of the request type '{type.Name}' has no text for a model.");
}

/// <summary>
/// Holds what the tools of typed requests need in one installation: the request types, the pipeline that runs
/// them, and the operations of the storage that a request changes.
/// </summary>
/// <remarks>
/// A typed request changes the indexes on this PC in every kind of installation that this module is composed in
/// today, so there is one set of operations. Immutable after construction and safe for concurrent use.
/// </remarks>
internal sealed class IndexRequests
{
    /// <summary>
    /// Composes the pipeline over the request types of the installation.
    /// </summary>
    /// <param name="registry">The request types that the installation offers.</param>
    /// <param name="local">The operations over the database on this PC.</param>
    /// <param name="recorder">Takes the record of each request.</param>
    internal IndexRequests(RequestRegistry<IndexRequestOperations> registry, IndexRequestOperations local, IRequestRecorder recorder)
    {
        ArgumentNullException.ThrowIfNull(local);
        Registry = registry;
        Local = local;
        Pipeline = new(registry, IndexToolEnvelope.Invocation, recorder);
    }

    /// <summary>
    /// Gets the request types that the installation offers.
    /// </summary>
    internal RequestRegistry<IndexRequestOperations> Registry { get; }

    /// <summary>
    /// Gets the pipeline that runs a request.
    /// </summary>
    internal RequestPipeline<IndexRequestOperations> Pipeline { get; }

    /// <summary>
    /// Gets the operations over the database on this PC.
    /// </summary>
    internal IndexRequestOperations Local { get; }
}
