using System.Globalization;
using Epic.Requests;
using Epic.Workspace.Contracts;

namespace Epic.Designer.Requests;

/// <summary>
/// One request type of Designer: what every type of the module shares.
/// </summary>
/// <remarks>
/// <para>
/// Every type is version 1, acts in one workspace, and demands the same actions: on a PC the write action of
/// Workspace and of Designer, as the tools demand them; on a shared host the write action of Designer only, because
/// the host limits the workspace by the address. A type that a shared host does not offer says so.
/// </para>
/// <para>
/// The handler of every type runs one operation of a Designer service through
/// <see cref="IDesignerRequestStore.RunAsync{T}"/>, which commits what it wrote with the record of the request. The
/// handler checks neither a repeat nor a version: the store and the service do.
/// </para>
/// </remarks>
/// <typeparam name="TTarget">What the address of the target is read into.</typeparam>
/// <typeparam name="TInput">The record that the input is read into.</typeparam>
public abstract class DesignerRequestType<TTarget, TInput> : RequestType<DesignerRequestOperations, TTarget, TInput>
    where TTarget : class
    where TInput : class
{
    private const string ExpectedVersion = DesignerRequestTypes.ExpectedVersion;

    private static readonly string[] s_local = [WorkspaceActions.Write, DesignerRequestActions.Write];
    private static readonly string[] s_shared = [DesignerRequestActions.Write];

    /// <summary>
    /// Sets what the request type is called and what it acts on.
    /// </summary>
    /// <param name="name">The name of the type: <c>designer</c>, a dot and the intent.</param>
    /// <param name="targetKind">The kind of thing the type acts on, as the list of request types names it.</param>
    private protected DesignerRequestType(string name, string targetKind) : base(name, 1, targetKind)
    {
    }

    /// <summary>
    /// Gets the precondition of a type whose request may carry the version it read: one that edits, or one that
    /// creates when it carries none.
    /// </summary>
    private protected static IReadOnlyList<RequestPrecondition> OptionalVersion { get; } = [new(ExpectedVersion, Required: false)];

    /// <summary>
    /// Gets the precondition of a type that always acts on a thing that exists.
    /// </summary>
    private protected static IReadOnlyList<RequestPrecondition> RequiredVersion { get; } = [new(ExpectedVersion, Required: true)];

    /// <summary>
    /// Gets whether a host that several people share offers the type. True by default.
    /// </summary>
    private protected virtual bool OfferedOnSharedHost => true;

    /// <summary>
    /// Gets whether a PC offers the type, on its own or connected to a host. True by default.
    /// </summary>
    private protected virtual bool OfferedOnPersonalComputer => true;

    /// <inheritdoc/>
    /// <remarks>
    /// On a PC the type demands <see cref="WorkspaceActions.Write"/> and <see cref="DesignerRequestActions.Write"/>;
    /// on a shared host only <see cref="DesignerRequestActions.Write"/>. It demands nothing where it is not offered.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a known kind.</exception>
    public sealed override IReadOnlyList<string>? ActionsIn(InstallationKind kind) => kind switch
    {
        InstallationKind.Standalone or InstallationKind.Connected => OfferedOnPersonalComputer ? s_local : null,
        InstallationKind.Shared => OfferedOnSharedHost ? s_shared : null,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>
    /// Reads the version that a request carries as <c>expectedVersion</c>.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="edits">
    /// True when the request edits a thing that exists and must carry the version; false when it creates one and must
    /// carry none; <see langword="null"/> when the service tells the two apart by the version.
    /// </param>
    /// <param name="version">The version, or <see langword="null"/> when the request carries none.</param>
    /// <returns>The refusal when the request breaks that rule or the version is no whole number; otherwise <see langword="null"/>.</returns>
    private protected static RequestResult.Refused? ReadVersion(RequestCall<TTarget, TInput> request, bool? edits, out long? version)
    {
        ArgumentNullException.ThrowIfNull(request);
        version = null;
        string field = $"{RequestEnvelope.Names.Preconditions}.{ExpectedVersion}";
        if (!request.Preconditions.TryGetValue(ExpectedVersion, out string? text))
        {
            return edits == true
                ? DesignerRefusals.InvalidInput(field, "An edit needs the version you last read of what it changes.",
                    "Read it again and send its version as expectedVersion.")
                : null;
        }

        if (edits == false)
        {
            return DesignerRefusals.InvalidInput(field, "A request that creates something carries no expectedVersion.",
                "Leave expectedVersion out, or send the request to the address of what it edits.");
        }

        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long read))
        {
            return DesignerRefusals.InvalidInput(field, "The version must be a whole number of 0 or more, written in digits.",
                "Send the version as you read it, such as \"3\".");
        }

        version = read;
        return null;
    }

    /// <summary>
    /// Reads the version that a request carries as <c>expectedVersion</c> as the text it is, for a thing whose version
    /// is no number, such as the wording version of a requirement. The service compares it.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="version">The version, or an empty text when the request carries none.</param>
    /// <returns>The refusal when the request carries no version; otherwise <see langword="null"/>.</returns>
    private protected static RequestResult.Refused? ReadVersionText(RequestCall<TTarget, TInput> request, out string version)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Preconditions.TryGetValue(ExpectedVersion, out string? text) && !string.IsNullOrWhiteSpace(text))
        {
            version = text;
            return null;
        }

        version = "";
        return DesignerRefusals.InvalidInput($"{RequestEnvelope.Names.Preconditions}.{ExpectedVersion}",
            "An edit needs the version you last read of what it changes.", "Read it again and send its version as expectedVersion.");
    }

    /// <summary>
    /// Reads an ID that the input gives as a UUID in text.
    /// </summary>
    /// <param name="text">The text, or <see langword="null"/> when the input leaves the field out.</param>
    /// <param name="field">The path of the field below the input, such as <c>parentFlowId</c>.</param>
    /// <param name="id">The ID, or <see langword="null"/> when the field is left out.</param>
    /// <returns>The refusal when the text is no UUID; otherwise <see langword="null"/>.</returns>
    private protected static RequestResult.Refused? ReadId(string? text, string field, out Guid? id)
    {
        id = null;
        if (text is null)
        {
            return null;
        }

        if (!Guid.TryParseExact(text, "D", out Guid read) || read == Guid.Empty)
        {
            return DesignerRefusals.InvalidInput($"{RequestEnvelope.Names.Input}.{field}", "The ID must be a UUID such as 0f8fad5b-d9cb-469f-a165-70867728950e.",
                "Copy the ID as Designer gave it, or make a new UUID for a new thing.");
        }

        id = read;
        return null;
    }

    /// <summary>
    /// Runs one operation of a Designer service as the request and answers what became of it.
    /// </summary>
    /// <typeparam name="T">The type of what the operation returns.</typeparam>
    /// <param name="services">The application operations.</param>
    /// <param name="request">The request.</param>
    /// <param name="workspaceId">The workspace the request writes in.</param>
    /// <param name="operation">Calls the one operation.</param>
    /// <param name="made">Names what the request made from what the operation returned.</param>
    /// <param name="cancellationToken">Ends the request before its commit.</param>
    /// <param name="refusal">
    /// What a refusal may say beyond the failure: the address of what exists for a request that creates, and the field
    /// that names a step. <see langword="null"/> for neither.
    /// </param>
    /// <returns>That the request is applied, or the refusal that a Designer failure becomes.</returns>
    private protected async ValueTask<RequestResult> RecordAsync<T>(DesignerRequestOperations services, RequestCall<TTarget, TInput> request,
        Guid workspaceId, Func<CancellationToken, Task<T>> operation, Func<T, RequestMade> made, CancellationToken cancellationToken,
        DesignerRefusalContext? refusal = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            DesignerRequestWrite<T> write = await services.Requests.RunAsync(request.Entry, request.Budget, workspaceId, operation, made,
                cancellationToken).ConfigureAwait(false);
            return write switch
            {
                DesignerRequestWrite<T>.Committed committed =>
                    new RequestResult.Applied(committed.Made.Effects, committed.Made.Difference, committed.Repeated),
                DesignerRequestWrite<T>.Reused => DesignerRefusals.RequestIdReused(),
                _ => throw new InvalidOperationException("The store answered a request in a way that a Designer request does not know.")
            };
        }
        catch (Exception error) when (DesignerRefusals.Refuses(error))
        {
            return DesignerRefusals.Of(error, Refusal(refusal));
        }
    }

    /// <summary>
    /// Completes what a refusal may say with whether the type takes <c>expectedVersion</c>.
    /// </summary>
    /// <param name="refusal">What the handler adds, or <see langword="null"/> for nothing.</param>
    /// <returns>The context of a refusal of this type.</returns>
    private protected DesignerRefusalContext Refusal(DesignerRefusalContext? refusal = null) =>
        (refusal ?? new DesignerRefusalContext(false)) with
        {
            ChecksVersion = Preconditions.Any(precondition => precondition.Name == ExpectedVersion)
        };

    /// <summary>
    /// Writes a version as the revision that an effect carries.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <returns>The version in digits.</returns>
    private protected static string Revision(long version) => version.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Names a thing that the request created.
    /// </summary>
    /// <param name="address">The address of the thing.</param>
    /// <param name="version">The version it has now, or <see langword="null"/> when the service does not say.</param>
    /// <returns>The effect.</returns>
    private protected static RequestEffect Created(string address, long? version = null) =>
        new(DesignerEffects.Created, address, Revision: version is { } value ? Revision(value) : null);

    /// <summary>
    /// Names a thing that the request changed.
    /// </summary>
    /// <param name="address">The address of the thing.</param>
    /// <param name="previous">The version it had, which the request carried.</param>
    /// <param name="version">The version it has now.</param>
    /// <returns>The effect.</returns>
    private protected static RequestEffect Revised(string address, long? previous, long version) =>
        new(DesignerEffects.Revised, address, previous is { } value ? Revision(value) : null, Revision(version));

    /// <summary>
    /// Names a thing that the request changed, whose version is a text such as a hash.
    /// </summary>
    /// <param name="address">The address of the thing.</param>
    /// <param name="previous">The version it had, which the request carried.</param>
    /// <param name="version">The version it has now.</param>
    /// <returns>The effect.</returns>
    private protected static RequestEffect Revised(string address, string previous, string version) =>
        new(DesignerEffects.Revised, address, previous, version);

    /// <summary>
    /// Writes the difference of a removal, with the reason the request gave.
    /// </summary>
    /// <param name="removed">What was removed, as a sentence without its period.</param>
    /// <param name="reason">The reason, or <see langword="null"/> for none.</param>
    /// <returns>The difference.</returns>
    private protected static string Removal(string removed, string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? removed + "." : $"{removed}. Reason: {reason.Trim()}";

    /// <summary>
    /// Names a thing that the request removed.
    /// </summary>
    /// <param name="address">The address the thing had.</param>
    /// <param name="previous">The version it had, which the request carried.</param>
    /// <returns>The effect.</returns>
    private protected static RequestEffect Removed(string address, long previous) =>
        new(DesignerEffects.Removed, address, Revision(previous));
}
