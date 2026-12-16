using System.Text.Json;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Modules.Designer.Requests;
using Epic.Requests;

namespace Epic.UnitTests.Designer;

/// <summary>
/// Runs a typed Designer request through the pipeline of a standalone installation, with the real request types and
/// catalogue, a double of each Designer service and a store double that runs the operation as the real store does.
/// </summary>
internal sealed class DesignerRequestHarness
{
    /// <summary>
    /// The workspace of every request.
    /// </summary>
    internal static readonly Guid WorkspaceId = new("1d7c2e5a-0b4f-4c3d-9e8a-6f5b4a3c2d1e");

    /// <summary>
    /// The ID of every request.
    /// </summary>
    internal static readonly Guid RequestId = new("5e4d3c2b-1a09-4f8e-8d7c-6b5a49382716");

    private static readonly JsonSerializerOptions s_input = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private readonly RequestPipeline<DesignerRequestOperations> _pipeline = new(DesignerRequestCatalog.Create(InstallationKind.Standalone),
        new ModuleInvocation("Designer access is not authorized.", static _ => null), new NoRecords());

    /// <summary>
    /// Gets the double of the four Designer services.
    /// </summary>
    internal DesignerServicesDouble Services { get; } = new();

    /// <summary>
    /// Gets the store double.
    /// </summary>
    internal RecordingRequestStore Store { get; } = new();

    /// <summary>
    /// Runs one request.
    /// </summary>
    /// <param name="type">The request type.</param>
    /// <param name="target">The address of the target.</param>
    /// <param name="input">The input record, which is sent as JSON with camel-case names and without absent members.</param>
    /// <param name="expectedVersion">The version the request carries, or <see langword="null"/> for none.</param>
    /// <returns>The receipt.</returns>
    internal async Task<RequestReceipt> RunAsync(string type, string target, object input, string? expectedVersion = null)
    {
        JsonElement? preconditions = expectedVersion is null
            ? null
            : JsonSerializer.SerializeToElement(new Dictionary<string, string> { [DesignerRequestTypes.ExpectedVersion] = expectedVersion });
        var envelope = new RequestEnvelope(type, 1, RequestId, target, preconditions, JsonSerializer.SerializeToElement(input, input.GetType(), s_input));
        var services = new DesignerRequestOperations(Services, Services, Services, Services, Store);
        return await _pipeline.RunAsync(envelope, new RequestOrigin(RequestDoor.ModelTool), new AllowAll(), services, CancellationToken.None);
    }

    /// <summary>
    /// Writes a call of a service as the double records it.
    /// </summary>
    /// <param name="operation">The name of the operation.</param>
    /// <param name="arguments">The arguments without the token.</param>
    /// <returns>The call as text.</returns>
    internal static string Call(string operation, params object?[] arguments) => $"{operation} {JsonSerializer.Serialize(arguments)}";

    private sealed class AllowAll : ICapabilityAuthorization
    {
        public bool Allows(string action) => true;

        public void Demand(string action)
        {
        }
    }

    private sealed class NoRecords : IRequestRecorder
    {
        public void Record(RequestRecord record)
        {
        }
    }
}
