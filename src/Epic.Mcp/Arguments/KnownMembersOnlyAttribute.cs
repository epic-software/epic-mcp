namespace Epic.Mcp;

/// <summary>
/// Marks an object parameter of a tool whose members must all be members that the tool knows, at every depth.
/// </summary>
/// <remarks>
/// Binding drops a member that it does not know. For most tools that is right, because the tool runs on what it got.
/// For a parameter that replaces what is stored as a whole, a misspelt member is data that is lost without a word. For
/// a marked parameter the tool boundary refuses such a member, with its path and the names that come nearest, before
/// the tool runs.
/// </remarks>
/// <param name="ignored">
/// Names of members of the object itself that are no part of it and are left out without a word, such as what a
/// result carries beside the object that a caller passes back. They are compared as binding compares the name of a member.
/// </param>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class KnownMembersOnlyAttribute(params string[] ignored) : Attribute
{
    /// <summary>
    /// Gets the names of the members that are left out without a word.
    /// </summary>
    public IReadOnlyList<string> Ignored { get; } = ignored;
}
