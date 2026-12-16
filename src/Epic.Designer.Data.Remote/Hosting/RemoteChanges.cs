using Epic.Designer.Contracts;

namespace Epic.Designer.Data.Remote.Hosting;

/// <summary>
/// Says that the remote Designer services do not change the models of a host.
/// </summary>
internal static class RemoteChanges
{
    /// <summary>
    /// What a caller of a change is told. Nothing is sent for it.
    /// </summary>
    internal const string ChangesNotOffered = "A connected Designer model is not changed from this PC; change the models on this PC instead.";

    /// <summary>
    /// Builds the failure of a change that the remote services do not offer. Nothing is sent for it.
    /// </summary>
    /// <typeparam name="T">What the change would have answered.</typeparam>
    /// <returns>The failed task.</returns>
    internal static Task<T> Refuse<T>() => Task.FromException<T>(new DesignerValidationException(ChangesNotOffered));

    /// <summary>
    /// Builds the failure of a change without an answer that the remote services do not offer. Nothing is sent for it.
    /// </summary>
    /// <returns>The failed task.</returns>
    internal static Task Refuse() => Task.FromException(new DesignerValidationException(ChangesNotOffered));
}
