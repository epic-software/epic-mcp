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
}

/// <summary>
/// Pairs a request type with the text a model reads about it, for the registry.
/// </summary>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
/// <param name="Type">The request type.</param>
/// <param name="Text">The text about it.</param>
public sealed record RequestRegistration<TServices>(RequestType<TServices> Type, RequestText Text);
