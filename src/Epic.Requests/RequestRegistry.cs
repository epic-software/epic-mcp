using System.Text.Json;

namespace Epic.Requests;

/// <summary>
/// One request type as an installation offers it: the type, its text, the actions it demands here, its contract
/// address, its example and the schema that checks its input.
/// </summary>
/// <remarks>Immutable after construction and safe for concurrent use.</remarks>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
public sealed class RegisteredRequest<TServices>
{
    internal RegisteredRequest(RequestType<TServices> type, RequestText text, IReadOnlyList<string> actions)
    {
        Type = type;
        Text = text;
        Actions = actions;
        ContractAddress = global::Epic.Requests.ContractAddress.Of(type.Name, type.Version);
        Schema = InputSchema.Of(type.InputType, text.Fields);
        Example = ReadExample(type, text.Example);
    }

    /// <summary>
    /// Gets the request type.
    /// </summary>
    public RequestType<TServices> Type { get; }

    /// <summary>
    /// Gets the text a model reads about the type.
    /// </summary>
    public RequestText Text { get; }

    /// <summary>
    /// Gets the actions that the type demands of a caller in this installation.
    /// </summary>
    public IReadOnlyList<string> Actions { get; }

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
                faults.Add(new("preconditions", "must be an object."));
            }
            else
            {
                foreach (JsonProperty member in stated.EnumerateObject())
                {
                    string field = $"preconditions.{member.Name}";
                    given.Add(member.Name);
                    if (!Type.Preconditions.Any(precondition => precondition.Name == member.Name))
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
            .Select(precondition => new SchemaFault($"preconditions.{precondition.Name}", "is required.")));
        faults.AddRange(Schema.Check(request.Input, "input"));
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
/// The constructor refuses a registration that would mislead a caller: a type outside the module, a type and
/// version given twice, a type that demands no action, text for a field or a precondition that the type does not
/// have, and an example that its own contract would refuse. Each of these is a programming error.
/// </para>
/// <para>
/// Immutable after construction and safe for concurrent use.
/// </para>
/// </remarks>
/// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
public sealed class RequestRegistry<TServices>
{
    private readonly RegisteredRequest<TServices>[] _requests;

    /// <summary>
    /// Builds the registry of one module for one kind of installation.
    /// </summary>
    /// <param name="module">Name of the module. Every request type of it starts with this name and a dot.</param>
    /// <param name="kind">The kind of installation that the module is composed in.</param>
    /// <param name="registrations">Every request type of the module with its text, in the order a caller reads them.</param>
    /// <exception cref="InvalidOperationException">A registration would mislead a caller, as the remarks list.</exception>
    public RequestRegistry(string module, InstallationKind kind, IEnumerable<RequestRegistration<TServices>> registrations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(module);
        ArgumentNullException.ThrowIfNull(registrations);
        Module = module;
        Kind = kind;
        var requests = new List<RegisteredRequest<TServices>>();
        foreach (RequestRegistration<TServices> registration in registrations)
        {
            ArgumentNullException.ThrowIfNull(registration);
            if (Register(registration.Type, registration.Text, requests) is { } request)
            {
                requests.Add(request);
            }
        }

        _requests = [.. requests];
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
    public IReadOnlyList<RegisteredRequest<TServices>> Requests => _requests;

    /// <summary>
    /// Gets the names of the request types that this installation offers, each once, in the order they were registered.
    /// </summary>
    public IReadOnlyList<string> TypeNames { get; }

    /// <summary>
    /// Gets the address that the list of request types of this installation is read by.
    /// </summary>
    public string CatalogueAddress => ContractAddress.OfCatalogue(Module);

    /// <summary>
    /// Finds the versions that this installation offers of a request type.
    /// </summary>
    /// <param name="type">Name of the request type, as a request gave it.</param>
    /// <returns>The versions in the order they were registered; empty when the installation has no such type.</returns>
    internal IReadOnlyList<RegisteredRequest<TServices>> Versions(string? type) =>
        [.. _requests.Where(request => string.Equals(request.Type.Name, type, StringComparison.Ordinal))];

    private RegisteredRequest<TServices>? Register(RequestType<TServices> type, RequestText text, List<RegisteredRequest<TServices>> registered)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(text);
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

        var request = new RegisteredRequest<TServices>(type, text, [.. actions]);
        if (!type.Names(request.Example.Target))
        {
            throw new InvalidOperationException($"The example of '{type.Name}' has a target that the type does not act on.");
        }

        return request.Faults(request.Example) is { Count: > 0 } faults
            ? throw new InvalidOperationException($"The example of '{type.Name}' breaks its own contract. {string.Join(" ", faults)}")
            : request;
    }
}
