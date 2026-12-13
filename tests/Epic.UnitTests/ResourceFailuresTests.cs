using Epic.Mcp;
using ModelContextProtocol;

namespace Epic.UnitTests;

/// <summary>
/// Checks which exception a failed resource read ends in.
/// </summary>
[Property("Boundary", "Unit")]
public sealed class ResourceFailuresTests
{
    private const string Message = "The index was not found.";

    /// <summary>
    /// An entity that does not exist is a protocol error with the code of invalid parameters, the code of a
    /// resource that is not found.
    /// </summary>
    [Test]
    public async Task ToException_NotFound_IsAProtocolErrorWithInvalidParameters()
    {
        // Arrange
        var cause = new InvalidOperationException("The row is missing.");
        var failure = new ToolFailure(ModuleErrorCodes.NotFound, ModuleFailure.NotFound, Message, null);

        // Act
        McpException actual = ResourceFailures.ToException(failure, cause);

        // Assert
        McpProtocolException protocol = (await Assert.That(actual).IsTypeOf<McpProtocolException>())!;
        await Assert.That(protocol.ErrorCode).IsEqualTo(McpErrorCode.InvalidParams);
        await Assert.That(protocol.Message).IsEqualTo(Message);
        await Assert.That(protocol.InnerException).IsSameReferenceAs(cause);
    }

    /// <summary>
    /// Every other failure names no code, so the SDK keeps the code it gives such an exception.
    /// </summary>
    /// <param name="kind">The classification of the failure.</param>
    [Test]
    [Arguments(ModuleFailure.Forbidden)]
    [Arguments(ModuleFailure.Throttled)]
    [Arguments(ModuleFailure.Validation)]
    [Arguments(ModuleFailure.Conflict)]
    [Arguments(ModuleFailure.Unavailable)]
    [Arguments(ModuleFailure.OutcomeUnknown)]
    public async Task ToException_OtherFailure_NamesNoCode(ModuleFailure kind)
    {
        // Arrange
        var failure = new ToolFailure("MOD100", kind, Message, null);

        // Act
        McpException actual = ResourceFailures.ToException(failure);

        // Assert
        await Assert.That(actual.GetType()).IsEqualTo(typeof(McpException));
        await Assert.That(actual.Message).IsEqualTo(Message);
        await Assert.That(actual.InnerException).IsNull();
    }
}
