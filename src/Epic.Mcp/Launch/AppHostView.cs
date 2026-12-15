using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp.Launch;

/// <summary>
/// Tells the app which host it may read from itself, and with which ticket.
/// </summary>
/// <remarks>
/// A client can display the app and refuse every call it makes. The page of the app may then still send requests of
/// its own to an address that its resource declares. The launch names that address and a short-lived, read-only ticket
/// in <c>_meta</c>, which a client hands to the app and not to the model. The content and the structured content of
/// the launch never hold them.
/// </remarks>
public static class AppHostView
{
    /// <summary>
    /// Names the <c>_meta</c> member of a launch result that holds the host of the app.
    /// </summary>
    public const string MetaKey = "epic/hostView";

    /// <summary>
    /// Adds the host and its ticket to a launch result.
    /// </summary>
    /// <remarks>
    /// The member is an object with <c>origin</c>, <c>ticket</c> and <c>expiresAt</c>. The moment is in universal time,
    /// to the second, in the form of the moment of the launch answers.
    /// </remarks>
    /// <param name="launch">The result of the tool that opens the app. Its <c>_meta</c> gains the member.</param>
    /// <param name="access">The host and the ticket.</param>
    /// <exception cref="ArgumentNullException"><paramref name="launch"/> or <paramref name="access"/> is <see langword="null"/>.</exception>
    public static void Attach(CallToolResult launch, AppHostAccess access)
    {
        ArgumentNullException.ThrowIfNull(launch);
        ArgumentNullException.ThrowIfNull(access);

        launch.Meta ??= new JsonObject();
        launch.Meta[MetaKey] = new JsonObject
        {
            ["origin"] = access.Origin,
            ["ticket"] = access.Ticket,
            ["expiresAt"] = JsonValue.Create(DateTimeOffset.FromUnixTimeSeconds(access.ExpiresAt.ToUnixTimeSeconds()))
        };
    }
}
