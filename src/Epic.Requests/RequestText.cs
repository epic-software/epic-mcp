using System.Collections.ObjectModel;

namespace Epic.Requests;

/// <summary>
/// One example of a request type, as its contract shows it to a model.
/// </summary>
/// <remarks>
/// The input is an instance of the input record of the request type, so the compiler holds the example to the
/// record. The registry writes it with the rules that read an input, and refuses an example that its own contract
/// would refuse.
/// </remarks>
/// <param name="RequestId">The request ID of the example.</param>
/// <param name="Target">The address the example acts on.</param>
/// <param name="Input">The input of the example, as an instance of the input record of the request type.</param>
public sealed record RequestExample(Guid RequestId, string Target, object Input)
{
    /// <summary>
    /// Gets the preconditions of the example, by name. Empty by default.
    /// </summary>
    public IReadOnlyDictionary<string, string> Preconditions { get; init; } = ReadOnlyDictionary<string, string>.Empty;
}

/// <summary>
/// The text a model reads about one request type. The module that registers the type supplies it.
/// </summary>
/// <remarks>
/// A request type lives in the application layer, which holds no text for a model. The module knows the kind of
/// installation and so the words that fit it, such as where a request stores what it adds.
/// </remarks>
/// <param name="Phrase">What the type does, in a few words that continue a sentence, such as <c>add a document</c>. The description of the tool lists them.</param>
/// <param name="Summary">What the type does, in one sentence, for the list of request types.</param>
/// <param name="Does">What the type does and when it is refused, for its contract.</param>
/// <param name="Target">What the target of a request must be the address of, for its contract.</param>
/// <param name="Example">One request of the type that its contract accepts.</param>
public sealed record RequestText(string Phrase, string Summary, string Does, string Target, RequestExample Example)
{
    /// <summary>
    /// Gets the text for the fields of the input, by the path of the field below the input, such as
    /// <c>fileName</c> or <c>mainPage.title</c>. A field that needs no text is left out.
    /// </summary>
    public IReadOnlyDictionary<string, string> Fields { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// Gets the text for each precondition that the request type declares, by its name.
    /// </summary>
    public IReadOnlyDictionary<string, string> Preconditions { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>
    /// Copies the text with dictionaries of its own, which nobody can change.
    /// </summary>
    /// <remarks>
    /// Whoever wrote the text still holds the dictionaries it was made with. The registry checks and keeps a copy, so
    /// what it checked is what a contract shows for as long as the registry lives.
    /// </remarks>
    /// <returns>The same text, with a copy of its fields, its preconditions and the preconditions of its example.</returns>
    internal RequestText Snapshot() => this with
    {
        Example = Example with { Preconditions = Copy(Example.Preconditions) },
        Fields = Copy(Fields),
        Preconditions = Copy(Preconditions)
    };

    // The names are compared ordinally, as the registry compares them, whatever the dictionary of the caller does.
    private static ReadOnlyDictionary<string, string> Copy(IReadOnlyDictionary<string, string> texts) =>
        new Dictionary<string, string>(texts, StringComparer.Ordinal).AsReadOnly();
}

/// <summary>
/// Pairs a request type with the text a model reads about it, for the registry.
/// </summary>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
/// <param name="Type">The request type.</param>
/// <param name="Text">The text about it.</param>
public sealed record RequestRegistration<TServices>(RequestType<TServices> Type, RequestText Text)
{
    /// <summary>
    /// Gets whether this version of the contract is deprecated: still served, and followed by a newer version that
    /// a caller is told to use. False by default.
    /// </summary>
    public bool Deprecated { get; init; }
}

/// <summary>
/// Names a version of a contract that an installation served once and serves no more.
/// </summary>
/// <remarks>
/// The registry keeps it so that a request in that version is refused with the address of the version that follows
/// it, and not as a version that never was.
/// </remarks>
/// <param name="Type">Name of the request type.</param>
/// <param name="Version">The version that is retired.</param>
public sealed record RetiredContract(string Type, int Version);

/// <summary>
/// The state of one version of a contract.
/// </summary>
public enum ContractState
{
    /// <summary>
    /// Served, and the version a caller is told to use.
    /// </summary>
    Supported,

    /// <summary>
    /// Still served, and followed by a newer version.
    /// </summary>
    Deprecated,

    /// <summary>
    /// Served no more. A request in it is refused with the address of the version that follows it.
    /// </summary>
    Retired
}

/// <summary>
/// Holds the name of each state of a contract version.
/// </summary>
public static class ContractStates
{
    /// <summary>
    /// Gets the name of a state as the list of request types carries it.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns>The name in lower case, such as <c>deprecated</c>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="state"/> is not a known state.</exception>
    public static string Name(this ContractState state) => state switch
    {
        ContractState.Supported => "supported",
        ContractState.Deprecated => "deprecated",
        ContractState.Retired => "retired",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}
