using System.Globalization;
using System.Text.Json;

namespace Epic.Requests;

/// <summary>
/// Writes what a caller reads about the request types of an installation: the list of them, and the contract of each.
/// </summary>
/// <remarks>
/// Both texts are generated from the registry. The schema in a contract is the document that checks every input,
/// so a contract cannot say something else than the check does.
/// </remarks>
public static class RequestContracts
{
    /// <summary>
    /// Writes the list of request types that an installation offers.
    /// </summary>
    /// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
    /// <param name="registry">The request types of the installation.</param>
    /// <param name="tool">Name of the tool that takes a request of these types.</param>
    /// <returns>
    /// One compact JSON object: the address of the list, the tool, and for each type its name, its versions with
    /// the state of each, what it does, the kind of thing it acts on and the permission it demands. A deprecated and
    /// a retired version name the contract that follows them.
    /// </returns>
    public static string Catalogue<TServices>(RequestRegistry<TServices> registry, string tool)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentException.ThrowIfNullOrWhiteSpace(tool);
        return RequestJson.Write(writer =>
        {
            writer.WriteStartObject();
            writer.WriteString("address", registry.CatalogueAddress);
            writer.WriteString("tool", tool);
            writer.WriteStartArray("requestTypes");
            foreach (string name in registry.TypeNames)
            {
                IReadOnlyList<RegisteredRequest<TServices>> versions = registry.Versions(name);
                // The newest version that is supported speaks for the type, or the newest one that is served.
                RegisteredRequest<TServices> newest = versions.Where(request => request.State == ContractState.Supported)
                    .DefaultIfEmpty(versions[0]).MaxBy(request => request.Type.Version)!;
                writer.WriteStartObject();
                writer.WriteString(RequestEnvelope.Names.Type, name);
                writer.WriteStartArray("versions");
                foreach (ContractVersion version in registry.VersionsOf(name))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber(RequestEnvelope.Names.Version, version.Version);
                    writer.WriteString("state", version.State.Name());
                    RequestJson.WriteOptional(writer, "successor", version.Successor);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteString("does", newest.Text.Summary);
                writer.WriteString(RequestEnvelope.Names.Target, newest.Type.TargetKind);
                writer.WriteString("permission", string.Join(", ", newest.Actions));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        });
    }

    /// <summary>
    /// Writes the contract of one version of a request type.
    /// </summary>
    /// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
    /// <param name="request">The request type as the installation offers it.</param>
    /// <returns>
    /// One compact JSON object: the type, the version, what it does, what its target is, its preconditions with their
    /// text, the JSON Schema of its input, and one example of a request. The contract of a deprecated version also
    /// holds its state and the address of the contract that follows it, after the version.
    /// </returns>
    public static string Contract<TServices>(RegisteredRequest<TServices> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequestJson.Write(writer =>
        {
            writer.WriteStartObject();
            // A contract says of each member of a request what it holds, under the name of that member.
            writer.WriteString(RequestEnvelope.Names.Type, request.Type.Name);
            writer.WriteNumber(RequestEnvelope.Names.Version, request.Type.Version);
            if (request.State != ContractState.Supported)
            {
                writer.WriteString("state", request.State.Name());
                RequestJson.WriteOptional(writer, "successor", request.Successor);
            }

            writer.WriteString("does", request.Text.Does);
            writer.WriteString(RequestEnvelope.Names.Target, request.Text.Target);
            writer.WriteStartObject(RequestEnvelope.Names.Preconditions);
            foreach (RequestPrecondition precondition in request.Type.Preconditions)
            {
                writer.WriteString(precondition.Name, request.Text.Preconditions[precondition.Name]);
            }

            writer.WriteEndObject();
            writer.WritePropertyName(RequestEnvelope.Names.Input);
            request.Schema.Document.WriteTo(writer);
            writer.WritePropertyName("example");
            WriteEnvelope(writer, request.Example);
            writer.WriteEndObject();
        });
    }

    /// <summary>
    /// Reads what a contract address names in an installation.
    /// </summary>
    /// <typeparam name="TServices">The application operations that the handlers of the module run on.</typeparam>
    /// <param name="registry">The request types of the installation.</param>
    /// <param name="tool">Name of the tool that takes a request of these types.</param>
    /// <param name="address">The address a caller gave.</param>
    /// <returns>
    /// The list of request types for the address of the list, the contract for the address of a version that the
    /// installation serves, and <see langword="null"/> for any other address, also that of a retired version.
    /// </returns>
    public static string? Read<TServices>(RequestRegistry<TServices> registry, string tool, string? address)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (string.Equals(address, registry.CatalogueAddress, StringComparison.Ordinal))
        {
            return Catalogue(registry, tool);
        }

        if (!ContractAddress.IsContractAddress(address))
        {
            return null;
        }

        string rest = address![ContractAddress.Prefix.Length..];
        int separator = rest.LastIndexOf('/', StringComparison.Ordinal);
        if (separator <= 0 || !int.TryParse(rest[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int version))
        {
            return null;
        }

        RegisteredRequest<TServices>? request = registry.Versions(rest[..separator]).FirstOrDefault(offered => offered.Type.Version == version);
        return request is null ? null : Contract(request);
    }

    private static void WriteEnvelope(Utf8JsonWriter writer, RequestEnvelope envelope)
    {
        writer.WriteStartObject();
        writer.WriteString(RequestEnvelope.Names.Type, envelope.Type);
        writer.WriteNumber(RequestEnvelope.Names.Version, envelope.Version);
        writer.WriteString(RequestEnvelope.Names.RequestId, envelope.RequestId.ToString("D"));
        writer.WriteString(RequestEnvelope.Names.Target, envelope.Target);
        if (envelope.Preconditions is { } preconditions)
        {
            writer.WritePropertyName(RequestEnvelope.Names.Preconditions);
            preconditions.WriteTo(writer);
        }

        writer.WritePropertyName(RequestEnvelope.Names.Input);
        envelope.Input.WriteTo(writer);
        writer.WriteEndObject();
    }
}
