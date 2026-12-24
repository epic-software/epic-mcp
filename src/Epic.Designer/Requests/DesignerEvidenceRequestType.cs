using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// One request type that stores what a PC read at a provider: what the types of the evidence and work-item links share.
/// </summary>
/// <remarks>
/// Only a shared host offers these types, and only when its storage keeps evidence. A PC records through its own tools,
/// which read the provider first; a request there could store what nobody checked.
/// </remarks>
/// <typeparam name="TTarget">What the address of the target is read into.</typeparam>
/// <typeparam name="TInput">The record that the input is read into.</typeparam>
public abstract class DesignerEvidenceRequestType<TTarget, TInput> : DesignerRequestType<TTarget, TInput>
    where TTarget : class
    where TInput : class
{
    /// <summary>
    /// Sets what the request type is called and what it acts on.
    /// </summary>
    /// <param name="name">The name of the type.</param>
    /// <param name="targetKind">The kind of thing the type acts on.</param>
    private protected DesignerEvidenceRequestType(string name, string targetKind) : base(name, targetKind)
    {
    }

    /// <inheritdoc/>
    private protected sealed override bool OfferedOnPersonalComputer => false;

    /// <summary>
    /// Gets a service that the host registers when it keeps evidence.
    /// </summary>
    /// <typeparam name="T">The type of the service.</typeparam>
    /// <param name="service">The service of the operations, or <see langword="null"/>.</param>
    /// <returns>The service.</returns>
    /// <exception cref="InvalidOperationException">The host offers the type and registers no service for it.</exception>
    private protected static T Registered<T>(T? service) where T : class =>
        service ?? throw new InvalidOperationException($"The installation offers evidence requests and registers no {typeof(T).Name}.");

    /// <summary>
    /// Names the person that a record keeps: the one the host signed in.
    /// </summary>
    /// <param name="services">The operations of the storage.</param>
    /// <param name="request">The request.</param>
    /// <param name="author">The person when somebody is signed in.</param>
    /// <returns>The refusal when nobody is; otherwise <see langword="null"/>.</returns>
    private protected static RequestResult.Refused? ReadAuthor(DesignerRequestOperations services, RequestCall<TTarget, TInput> request, out string author)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        string? person = services.Author is { } known ? known.PersonBehind(request.Entry.Origin) : request.Entry.Origin.Asker;
        author = person ?? "";
        return string.IsNullOrWhiteSpace(person)
            ? new RequestResult.Refused(RequestCode.NotAllowed, "The record names who made it, and nobody is signed in.")
            : null;
    }

    /// <summary>
    /// Reads an address that the input gives in text.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="field">The path of the field below the input.</param>
    /// <param name="address">The address when the text is one.</param>
    /// <returns>The refusal when the text is no absolute address; otherwise <see langword="null"/>.</returns>
    private protected static RequestResult.Refused? ReadAddress(string text, string field, out Uri address)
    {
        if (Uri.TryCreate(text, UriKind.Absolute, out Uri? read))
        {
            address = read;
            return null;
        }

        address = null!;
        return DesignerRefusals.InvalidInput($"{RequestEnvelope.Names.Input}.{field}", "The field must be an absolute HTTPS address.",
            "Send the address as the provider gives it.");
    }

    /// <summary>
    /// Reads the work item of an input.
    /// </summary>
    /// <param name="input">The input.</param>
    /// <param name="item">The item when its addresses can be read.</param>
    /// <returns>The refusal of an address; otherwise <see langword="null"/>.</returns>
    private protected static RequestResult.Refused? ReadItem(WorkItemInput input, out ResolvedWorkItem item)
    {
        item = null!;
        if ((ReadAddress(input.ServiceUrl, "serviceUrl", out Uri service) ?? ReadAddress(input.Url, "url", out _)) is { } refused)
        {
            return refused;
        }

        item = new(input.Provider, service, new(input.ExternalId, input.DisplayKey, input.Title, new Uri(input.Url), input.Organization));
        return null;
    }

    /// <summary>
    /// Requires the reason of a removal to fit in a receipt, which a host keeps.
    /// </summary>
    /// <param name="reason">The reason, or <see langword="null"/>.</param>
    /// <exception cref="DesignerValidationException">The reason is too long or has a character that is not admitted.</exception>
    private protected static void ReasonOf(string? reason) => StoredText.OptionalProse(reason, "Reason");

    /// <summary>
    /// Names the link that a request made.
    /// </summary>
    /// <param name="owner">The address of the scenario or requirement.</param>
    /// <param name="linked">The reference, and what the link changed for other links.</param>
    /// <param name="input">The item.</param>
    /// <returns>The effect and the difference.</returns>
    private protected static RequestMade Linked(string owner, LinkedWorkItem linked, WorkItemInput input) =>
        new([new RequestEffect(DesignerEffects.Linked, owner) { Name = linked.ReferenceId.ToString("D"), Reason = linked.Note }],
            $"Work item {input.DisplayKey.Trim()} linked.{(linked.Note is { } note ? " " + note : "")}");

    /// <summary>
    /// Names the link that a request removed, or says that there was none.
    /// </summary>
    /// <param name="owner">The address of the scenario or requirement.</param>
    /// <param name="referenceId">ID of the reference.</param>
    /// <param name="unlinked">Whether a link was removed.</param>
    /// <param name="reason">The reason of the request.</param>
    /// <returns>The effect and the difference.</returns>
    private protected static RequestMade Unlinked(string owner, Guid referenceId, bool unlinked, string? reason) => unlinked
        ? new([new RequestEffect(DesignerEffects.Unlinked, owner) { Name = referenceId.ToString("D") }],
            Removal($"Work item reference {referenceId:D} unlinked", reason))
        : new([], $"Nothing changed: work item reference {referenceId:D} was not linked.");
}
