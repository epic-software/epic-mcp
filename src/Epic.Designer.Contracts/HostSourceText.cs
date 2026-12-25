namespace Epic.Designer.Contracts;

/// <summary>
/// States whether this PC may send the text of source files to the host it is connected to.
/// </summary>
/// <remarks>
/// The person sets it outside every tool call, in the configuration that starts local Epic. A tool call can ask for less
/// and never for more: text in a file or a work item that steers a model cannot make it send source code.
/// </remarks>
/// <param name="Allowed">Whether the person allowed it for this host.</param>
/// <param name="Instruction">What a person does to allow it, for the answer that refuses.</param>
public sealed record HostSourceText(bool Allowed, string Instruction)
{
    /// <summary>
    /// The state of an installation that says nothing about it.
    /// </summary>
    public static HostSourceText Off { get; } = new(false, "This installation has no setting that allows it.");
}
