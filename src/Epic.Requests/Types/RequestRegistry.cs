using System.Text.Json;

namespace Epic.Requests;

/// <summary>
/// One version of a request type as an installation offers it: the type, its text, the actions it demands here,
/// the state of its contract, its contract address, its example and the schema that checks its input.
/// </summary>
/// <remarks>Immutable after construction and safe for concurrent use.</remarks>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
public sealed class RegisteredRequest<TServices>
{
    internal RegisteredRequest(RequestType<TServices> type, RequestText text, IReadOnlyList<string> actions, bool deprecated)
    {
        Type = type;
        Text = text;
        Actions = actions;
        State = deprecated ? ContractState.Deprecated : ContractState.Supported;
        ContractAddress = global::Epic.Requests.ContractAddress.Of(type.Name, type.Version);
        Schema = InputSchema.Of(type.InputType, text.Fields);
        Example = ReadExample(type, text.Example);
    }

    /// <summary>
    /// Gets the request type.
    /// </summary>
    public RequestType<TServices> Type { get; }

    /// <summary>
    /// Gets the text a model reads about the type, as it was when the type was registered.
    /// </summary>
    public RequestText Text { get; }

    /// <summary>
    /// Gets the actions that the type demands of a caller in this installation.
    /// </summary>
    public IReadOnlyList<string> Actions { get; }

    /// <summary>
    /// Gets the state of this version of the contract: supported, or deprecated and still served.
    /// </summary>
    public ContractState State { get; }

    /// <summary>
    /// Gets the address of the contract that follows this version, for a deprecated version, or
    /// <see langword="null"/> for a supported one.
    /// </summary>
    public string? Successor { get; internal set; }

    /// <summary>
    /// Gets the address that the contract of the type is read by.
    /// </summary>
    public string ContractAddress { get; }

    /// <summary>
    /// Gets the example of the contract as a request that a caller could send.
    /// </summary>
    public RequestEnvelope Example { get; }

    /// <summary>
    /// Gets the schema of the input, which the contract publishes and every input is checked against.
    /// </summary>
    internal InputSchema Schema { get; }

    /// <summary>
    /// Lists where the preconditions and the input of a request break the contract of the type.
    /// </summary>
    /// <param name="request">A request of this type.</param>
    /// <returns>One sentence for each fault, each starting with the path of the field; empty when the request keeps the contract.</returns>
    public IReadOnlyList<string> Faults(RequestEnvelope request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return [.. FindFaults(request, out _).Select(fault => $"{fault.Field} {fault.Reason}")];
    }

    /// <summary>
    /// Checks the preconditions and the input of a request against the contract, and reads the preconditions.
    /// </summary>
    /// <param name="request">A request of this type.</param>
    /// <param name="preconditions">The preconditions that the request gave and the type declares, by name.</param>
    /// <returns>The faults; empty when the request keeps the contract.</returns>
    internal IReadOnlyList<SchemaFault> FindFaults(RequestEnvelope request, out IReadOnlyDictionary<string, string> preconditions)
    {
        var faults = new List<SchemaFault>();
        var read = new Dictionary<string, string>(StringComparer.Ordinal);
        var given = new HashSet<string>(StringComparer.Ordinal);
        if (request.Preconditions is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } stated)
        {
            if (stated.ValueKind != JsonValueKind.Object)
            {
                faults.Add(new(RequestEnvelope.Names.Preconditions, "must be an object."));
            }
            else
            {
                foreach (JsonProperty member in stated.EnumerateObject())
                {
                    string field = $"{RequestEnvelope.Names.Preconditions}.{member.Name}";
                    if (!given.Add(member.Name))
                    {
                        faults.Add(new(field, InputSchema.GivenTwice));
                    }
                    else if (!Type.Preconditions.Any(precondition => precondition.Name == member.Name))
                    {
                        faults.Add(new(field, "is not a precondition of this request type."));
                    }
                    else if (member.Value.ValueKind != JsonValueKind.String)
                    {
                        faults.Add(new(field, "must be a string."));
                    }
                    else
                    {
                        read[member.Name] = member.Value.GetString()!;
                    }
                }
            }
        }

        faults.AddRange(Type.Preconditions.Where(precondition => precondition.Required && !given.Contains(precondition.Name))
            .Select(precondition => new SchemaFault($"{RequestEnvelope.Names.Preconditions}.{precondition.Name}", "is required.")));
        faults.AddRange(Schema.Check(request.Input, RequestEnvelope.Names.Input));
        preconditions = read;
        return faults;
    }

    private static RequestEnvelope ReadExample(RequestType<TServices> type, RequestExample example)
    {
        if (example.Input is null || !type.InputType.IsInstanceOfType(example.Input))
        {
            throw new InvalidOperationException($"The example of '{type.Name}' must give its input as a '{type.InputType.Name}'.");
        }

        JsonElement input = JsonSerializer.SerializeToElement(example.Input, type.InputType, RequestJson.Input);
        JsonElement? preconditions = example.Preconditions.Count == 0 ? null : JsonSerializer.SerializeToElement(example.Preconditions);
        return new(type.Name, type.Version, example.RequestId, example.Target, preconditions, input);
    }
}

/// <summary>
/// The request types that one module offers in one installation.
/// </summary>
/// <remarks>
/// <para>
/// A module builds its registry where it is composed, from all of its request types. The registry keeps the types
/// that the kind of installation offers. Everything a caller meets about request types comes from it: the names
/// that a tool lists, the list of request types, each contract, and the types that the pipeline runs. They cannot
/// differ, because nobody writes them by hand.
/// </para>
/// <para>
/// A version of a contract has a state. A supported version is the one a caller is told to use. A deprecated
/// version is still served and names the supported version that follows it. A retired version is served no more:
/// the registry keeps its name, so that a request in it is refused with the address of the version that follows.
/// </para>
/// <para>
/// The constructor refuses a registration that would mislead a caller: a type outside the module, a type and
/// version given twice, a type that demands no action, text for a field or a precondition that the type does not
/// have, an example that its own contract would refuse, and a deprecated or a retired version that no newer
/// supported version follows. Each of these is a programming error.
/// </para>
/// <para>
/// Immutable after construction and safe for concurrent use. The registry keeps a copy of the text of each
/// registration, so a caller that changes its dictionaries afterwards changes nothing here.
/// </para>
/// </remarks>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
public sealed class RequestRegistry<TServices>
{
    private readonly RegisteredRequest<TServices>[] _requests;
    private readonly ContractVersion[] _retired;

    /// <summary>
    /// Builds the registry of one module for one kind of installation.
    /// </summary>
    /// <param name="module">Name of the module. Every request type of it starts with this name and a dot.</param>
    /// <param name="kind">The kind of installation that the module is composed in.</param>
    /// <param name="registrations">Every version of every request type of the module that is served, with its text, in the order a caller reads them.</param>
    /// <param name="retired">The versions that were served once and are served no more. None by default.</param>
    /// <exception cref="InvalidOperationException">A registration would mislead a caller, as the remarks list.</exception>
    public RequestRegistry(string module, InstallationKind kind, IEnumerable<RequestRegistration<TServices>> registrations,
        IEnumerable<RetiredContract>? retired = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        ArgumentNullException.ThrowIfNull(registrations);
        Module = module;
        Kind = kind;
        var requests = new List<RegisteredRequest<TServices>>();
        var known = new HashSet<string>(StringComparer.Ordinal);
        foreach (RequestRegistration<TServices> registration in registrations)
        {
            ArgumentNullException.ThrowIfNull(registration);
            ArgumentNullException.ThrowIfNull(registration.Type);
            known.Add(registration.Type.Name);
            if (Register(registration, requests) is { } request)
            {
                requests.Add(request);
            }
        }

        foreach (RegisteredRequest<TServices> request in requests.Where(request => request.State == ContractState.Deprecated))
        {
            request.Successor = SuccessorOf(request.Type.Name, request.Type.Version, requests)
                ?? throw new InvalidOperationException(
                    $"Version {request.Type.Version} of '{request.Type.Name}' is deprecated, and no newer supported version follows it.");
        }

        _requests = [.. requests];
        Requests = Array.AsReadOnly(_requests);
        _retired = [.. Retire(retired ?? [], known, requests)];
        TypeNames = [.. _requests.Select(request => request.Type.Name).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>
    /// Gets the name of the module.
    /// </summary>
    public string Module { get; }

    /// <summary>
    /// Gets the kind of installation that the registry was built for.
    /// </summary>
    public InstallationKind Kind { get; }

    /// <summary>
    /// Gets the request types that this installation offers, each version of a type as its own entry, in the order
    /// they were registered.
    /// </summary>
    public IReadOnlyList<RegisteredRequest<TServices>> Requests { get; }

    /// <summary>
    /// Gets the names of the request types that this installation offers, each once, in the order they were registered.
    /// </summary>
    public IReadOnlyList<string> TypeNames { get; }

    /// <summary>
    /// Gets the address that the list of request types of this installation is read by.
    /// </summary>
    public string CatalogueAddress => ContractAddress.OfCatalogue(Module);

    /// <summary>
    /// Lists every version of a request type that this installation serves or served, with its state.
    /// </summary>
    /// <param name="type">Name of the request type.</param>
    /// <returns>The versions from the oldest to the newest; empty when the installation has no such type.</returns>
    public IReadOnlyList<ContractVersion> VersionsOf(string type) =>
    [
        .. _requests.Where(request => string.Equals(request.Type.Name, type, StringComparison.Ordinal))
            .Select(request => new ContractVersion(request.Type.Name, request.Type.Version, request.State, request.Successor))
            .Concat(_retired.Where(version => string.Equals(version.Type, type, StringComparison.Ordinal)))
            .OrderBy(version => version.Version)
    ];

    /// <summary>
    /// Finds the versions that this installation serves of a request type.
    /// </summary>
    /// <param name="type">Name of the request type, as a request gave it.</param>
    /// <returns>The versions in the order they were registered; empty when the installation has no such type.</returns>
    internal IReadOnlyList<RegisteredRequest<TServices>> Versions(string? type) =>
        [.. _requests.Where(request => string.Equals(request.Type.Name, type, StringComparison.Ordinal))];

    /// <summary>
    /// Finds the contract that follows a retired version.
    /// </summary>
    /// <param name="type">Name of the request type, as a request gave it.</param>
    /// <param name="version">The version that the request named.</param>
    /// <returns>The address of the contract that follows it, or <see langword="null"/> when that version is not a retired one.</returns>
    internal string? SuccessorOfRetired(string? type, int version) =>
        _retired.FirstOrDefault(retired => string.Equals(retired.Type, type, StringComparison.Ordinal) && retired.Version == version)?.Successor;

    // The newest supported version of a type that is newer than a version, as the address of its contract.
    private static string? SuccessorOf(string type, int version, List<RegisteredRequest<TServices>> requests) =>
        requests.Where(request => request.Type.Name == type && request.State == ContractState.Supported && request.Type.Version > version)
            .MaxBy(request => request.Type.Version)?.ContractAddress;

    private IEnumerable<ContractVersion> Retire(IEnumerable<RetiredContract> retired, HashSet<string> known, List<RegisteredRequest<TServices>> requests)
    {
        var seen = new HashSet<(string, int)>();
        foreach (RetiredContract contract in retired)
        {
            ArgumentNullException.ThrowIfNull(contract);
            if (!known.Contains(contract.Type))
            {
                throw new InvalidOperationException($"The retired version {contract.Version} names '{contract.Type}', which is no request type of the module '{Module}'.");
            }

            if (!seen.Add((contract.Type, contract.Version)) || requests.Any(request => request.Type.Name == contract.Type && request.Type.Version == contract.Version))
            {
                throw new InvalidOperationException($"Version {contract.Version} of the request type '{contract.Type}' is registered twice.");
            }

            if (!requests.Any(request => request.Type.Name == contract.Type))
            {
                // This kind of installation does not offer the type, so it has no retired version of it either.
                continue;
            }

            yield return new(contract.Type, contract.Version, ContractState.Retired, SuccessorOf(contract.Type, contract.Version, requests)
                ?? throw new InvalidOperationException(
                    $"Version {contract.Version} of '{contract.Type}' is retired, and no newer supported version follows it."));
        }
    }

    private RegisteredRequest<TServices>? Register(RequestRegistration<TServices> registration, List<RegisteredRequest<TServices>> registered)
    {
        RequestType<TServices> type = registration.Type;
        ArgumentNullException.ThrowIfNull(registration.Text);
        // The copy is taken before the checks below, so what they check is what the registry keeps.
        RequestText text = registration.Text.Snapshot();
        if (!type.Name.StartsWith(Module + ".", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"The request type '{type.Name}' does not belong to the module '{Module}'.");
        }

        if (type.ActionsIn(Kind) is not { } actions)
        {
            // This kind of installation does not offer the type.
            return null;
        }

        if (actions.Count == 0 || actions.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidOperationException($"The request type '{type.Name}' must demand at least one action where it is offered.");
        }

        if (registered.Any(other => other.Type.Name == type.Name && other.Type.Version == type.Version))
        {
            throw new InvalidOperationException($"Version {type.Version} of the request type '{type.Name}' is registered twice.");
        }

        if (new[] { text.Phrase, text.Summary, text.Does, text.Target }.Any(string.IsNullOrWhiteSpace))
        {
            throw new InvalidOperationException($"The request type '{type.Name}' needs a phrase, a summary, a description and a target text.");
        }

        string[] declared = [.. type.Preconditions.Select(precondition => precondition.Name).Order(StringComparer.Ordinal)];
        if (!declared.SequenceEqual(text.Preconditions.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"The text of '{type.Name}' must describe exactly the preconditions that the type declares.");
        }

        var request = new RegisteredRequest<TServices>(type, text, [.. actions], registration.Deprecated);
        if (!type.Names(request.Example.Target))
        {
            throw new InvalidOperationException($"The example of '{type.Name}' has a target that the type does not act on.");
        }

        return request.Faults(request.Example) is { Count: > 0 } faults
            ? throw new InvalidOperationException($"The example of '{type.Name}' breaks its own contract. {string.Join(" ", faults)}")
            : request;
    }
}

/// <summary>
/// One version of the contract of a request type, with its state in an installation.
/// </summary>
/// <param name="Type">Name of the request type.</param>
/// <param name="Version">The version.</param>
/// <param name="State">Whether the version is supported, deprecated or retired.</param>
/// <param name="Successor">
/// The address of the contract that follows a deprecated or a retired version, or <see langword="null"/> for a
/// supported one.
/// </param>
public sealed record ContractVersion(string Type, int Version, ContractState State, string? Successor);
