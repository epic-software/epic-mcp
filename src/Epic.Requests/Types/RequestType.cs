using System.Text.Json;
using System.Text.RegularExpressions;

namespace Epic.Requests;

/// <summary>
/// Names one thing that a request type lets a caller demand of the state before the request is applied.
/// </summary>
/// <param name="Name">Name of the precondition in the envelope, such as <c>expectedRevision</c>.</param>
/// <param name="Required">True when every request of the type must give it.</param>
public sealed record RequestPrecondition(string Name, bool Required);

/// <summary>
/// One request as its handler gets it: read, permitted and checked against the contract.
/// </summary>
/// <typeparam name="TTarget">What the address of the target was read into.</typeparam>
/// <typeparam name="TInput">The record that the input was read into.</typeparam>
/// <param name="Entry">
/// What the store keeps of the request when it commits: its ID, its type, its fingerprint, its target and where it
/// came from. The handler hands it to its one operation, which looks the request up by it and adds it inside the write.
/// </param>
/// <param name="Target">What the request acts on.</param>
/// <param name="Input">The fields of the request.</param>
/// <param name="Preconditions">The preconditions that the request gave, by name. Empty when it gave none.</param>
/// <param name="Budget">Draws the budget of the effect. The one operation calls it inside its write, once the request is known to be new.</param>
public sealed record RequestCall<TTarget, TInput>(RequestEntry Entry, TTarget Target, TInput Input,
    IReadOnlyDictionary<string, string> Preconditions, RequestBudget Budget)
{
    /// <summary>
    /// Gets the ID of the request.
    /// </summary>
    public Guid RequestId => Entry.RequestId;
}

/// <summary>
/// One request type of a module, as the registry and the pipeline know it.
/// </summary>
/// <remarks>
/// A module derives its request types from <see cref="RequestType{TServices, TTarget, TInput}"/>. This base holds
/// what does not depend on the types of the target and the input.
/// </remarks>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
public abstract class RequestType<TServices>
{
    private protected RequestType(string name, int version, string targetKind)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetKind);
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        if (!RequestNames.IsTypeName(name))
        {
            throw new ArgumentException($"'{name}' is not a request type name. Use the module, a dot and the intent in lower snake case.", nameof(name));
        }

        Name = name;
        Version = version;
        TargetKind = targetKind;
    }

    /// <summary>
    /// Gets the name of the request type: the module, a dot and the intent, such as <c>index.add_document</c>.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the version of the contract. A contract changes by a new version and never in place.
    /// </summary>
    public int Version { get; }

    /// <summary>
    /// Gets the kind of thing the request type acts on, as the list of request types names it, such as <c>index</c>.
    /// </summary>
    public string TargetKind { get; }

    /// <summary>
    /// Gets how a request of this type completes. In one commit by default.
    /// </summary>
    public virtual RequestCompletion Completion => RequestCompletion.InOneCommit;

    /// <summary>
    /// Gets the preconditions that a request of this type may give. Empty by default.
    /// </summary>
    public virtual IReadOnlyList<RequestPrecondition> Preconditions => [];

    /// <summary>
    /// Gets the record type that the input is read into and that the schema of the contract is generated from.
    /// </summary>
    public abstract Type InputType { get; }

    /// <summary>
    /// Gets the actions that the request type demands of a caller in a kind of installation.
    /// </summary>
    /// <param name="kind">The kind of installation that the module is composed in.</param>
    /// <returns>The actions, at least one, or <see langword="null"/> when the kind does not offer the request type.</returns>
    public abstract IReadOnlyList<string>? ActionsIn(InstallationKind kind);

    /// <summary>
    /// Tells whether an address names the kind of thing the request type acts on.
    /// </summary>
    /// <param name="target">The address a caller gave as the target.</param>
    /// <returns>True when the request type can act on what the address names.</returns>
    public bool Names(string target) => target is not null && FindTarget(target) is not null;

    /// <summary>
    /// Reads the target of a request.
    /// </summary>
    /// <param name="target">The address a caller gave.</param>
    /// <returns>The target, or <see langword="null"/> when the address does not name the kind of thing the request type acts on.</returns>
    internal abstract object? FindTarget(string target);

    /// <summary>
    /// Writes the address of a target in its one form.
    /// </summary>
    /// <param name="target">The target as <see cref="FindTarget"/> read it.</param>
    /// <returns>The address that a permission check, the fingerprint and the record of requests hold.</returns>
    internal abstract string CanonicalTarget(object target);

    /// <summary>
    /// Reads the input into its record and runs the handler.
    /// </summary>
    /// <param name="services">The application operations to run on.</param>
    /// <param name="entry">What the store keeps of the request when it commits.</param>
    /// <param name="target">The target as <see cref="FindTarget"/> read it.</param>
    /// <param name="input">The input, which passed the schema of the contract.</param>
    /// <param name="preconditions">The preconditions the request gave, by name.</param>
    /// <param name="budget">Draws the budget of the effect inside the write.</param>
    /// <param name="cancellationToken">Cancels the operation before it commits.</param>
    /// <returns>What the handler answered.</returns>
    internal abstract ValueTask<RequestResult> RunAsync(TServices services, RequestEntry entry, object target, JsonElement input,
        IReadOnlyDictionary<string, string> preconditions, RequestBudget budget, CancellationToken cancellationToken);
}

/// <summary>
/// Holds the form of the name of a request type.
/// </summary>
internal static partial class RequestNames
{
    /// <summary>
    /// Tells whether a text has the form of a request type name: the module, a dot and the intent in lower snake case.
    /// </summary>
    /// <param name="name">The text.</param>
    /// <returns>True for a name such as <c>index.add_document</c>.</returns>
    internal static bool IsTypeName(string name) => TypeName().IsMatch(name);

    [GeneratedRegex("^[a-z][a-z0-9]*(-[a-z0-9]+)*\\.[a-z][a-z0-9]*(_[a-z0-9]+)*$")]
    private static partial Regex TypeName();
}

/// <summary>
/// One request type of a module: what it is called, what it acts on, what it demands of a caller, and the handler
/// that runs it.
/// </summary>
/// <remarks>
/// <para>
/// A request type holds no state and no service. The pipeline hands the application operations to
/// <see cref="RunAsync(TServices, RequestCall{TTarget, TInput}, CancellationToken)"/> with each request, so one
/// instance serves every request and every storage.
/// </para>
/// <para>
/// The handler calls one application operation. For a type that completes in one commit, that operation commits
/// once: all of the request applies or none of it does. Inside its write the store looks the request up in the
/// record of requests, compares any precondition, draws the budget of the effect, writes, and adds the row of the
/// request. The handler checks neither the repeat nor the precondition beforehand, because only the store can tell
/// without a race, and it writes no repeat rule of its own.
/// </para>
/// <para>
/// The text a model reads about the type is not part of it. The module that registers the type supplies that text.
/// </para>
/// </remarks>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
/// <typeparam name="TTarget">What the address of the target is read into.</typeparam>
/// <typeparam name="TInput">
/// The record that the input is read into. Its members are the fields of the contract: a member that may be null is
/// a field a caller may leave out.
/// </typeparam>
public abstract class RequestType<TServices, TTarget, TInput> : RequestType<TServices>
    where TTarget : class
    where TInput : class
{
    /// <summary>
    /// Sets what the request type is called and what it acts on.
    /// </summary>
    /// <param name="name">The module, a dot and the intent in lower snake case, such as <c>index.add_document</c>.</param>
    /// <param name="version">Version of the contract, from 1.</param>
    /// <param name="targetKind">The kind of thing the type acts on, as the list of request types names it.</param>
    /// <exception cref="ArgumentException">The name does not have the form of a request type name, or the target kind is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The version is less than 1.</exception>
    protected RequestType(string name, int version, string targetKind) : base(name, version, targetKind)
    {
    }

    /// <inheritdoc/>
    public sealed override Type InputType => typeof(TInput);

    /// <summary>
    /// Reads the address of a target.
    /// </summary>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>The target, or <see langword="null"/> when the address does not name the kind of thing the type acts on.</returns>
    protected abstract TTarget? ReadTarget(string address);

    /// <summary>
    /// Writes the address of a target in its one form.
    /// </summary>
    /// <param name="target">The target as <see cref="ReadTarget"/> read it.</param>
    /// <returns>
    /// The address of the target. Two spellings that <see cref="ReadTarget"/> reads as one target give one address.
    /// </returns>
    /// <remarks>
    /// A permission check, the fingerprint and the record of requests hold this address and not the text a caller
    /// sent, so a rule on a target cannot be passed with another spelling of it.
    /// </remarks>
    protected abstract string AddressOf(TTarget target);

    /// <summary>
    /// Runs the one application operation of the request.
    /// </summary>
    /// <param name="services">The application operations to run on.</param>
    /// <param name="request">The request: what the store keeps of it, its target, its input, its preconditions and its budget.</param>
    /// <param name="cancellationToken">Cancels the operation before it commits.</param>
    /// <returns>
    /// That the request is applied, with its effects, that it is accepted as an operation, or the refusal that the
    /// operation could tell. A failure that the handler cannot tell apart leaves it as an exception of the module.
    /// </returns>
    protected abstract ValueTask<RequestResult> RunAsync(TServices services, RequestCall<TTarget, TInput> request, CancellationToken cancellationToken);

    /// <inheritdoc/>
    internal sealed override object? FindTarget(string target) => ReadTarget(target);

    /// <inheritdoc/>
    internal sealed override string CanonicalTarget(object target) => AddressOf((TTarget)target);

    /// <inheritdoc/>
    internal sealed override ValueTask<RequestResult> RunAsync(TServices services, RequestEntry entry, object target, JsonElement input,
        IReadOnlyDictionary<string, string> preconditions, RequestBudget budget, CancellationToken cancellationToken)
    {
        TInput? read;
        try
        {
            read = input.Deserialize<TInput>(RequestJson.Input);
        }
        catch (JsonException)
        {
            read = null;
        }

        // The schema of the contract passed, so this is a difference between the schema and the record. Refuse and write nothing.
        if (read is null)
        {
            var refusal = new RequestResult.Refused(RequestCode.InvalidInput,
                "The input could not be read as the contract of the request type describes it.")
            {
                Field = RequestEnvelope.Names.Input
            };
            return ValueTask.FromResult<RequestResult>(refusal);
        }

        return RunAsync(services, new RequestCall<TTarget, TInput>(entry, (TTarget)target, read, preconditions, budget), cancellationToken);
    }
}
