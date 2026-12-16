using Epic.Designer.Contracts;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Says that a host that several people share does not offer an operation.
/// </summary>
internal static class SharedHost
{
    /// <summary>
    /// Builds the failure of an operation that a shared host does not offer. Nothing is sent for it.
    /// </summary>
    /// <returns>The failure.</returns>
    internal static DesignerValidationException NotAvailable() => new("This change is not available on a shared host.");
}
