namespace Epic.Configuration;

/// <summary>Describes an owner page without exposing its implementation or credentials.</summary>
/// <param name="Id">Page identity, unique over the pages of both scopes.</param>
/// <param name="Title">Display title.</param>
/// <param name="ReadAction">Capability action that reading the page demands.</param>
/// <param name="SaveAction">Capability action that saving the page demands.</param>
/// <param name="Fields">Fields of the page in display order.</param>
/// <param name="Scope">
/// Whose settings the page holds: <see cref="ConfigurationScopes.Installation"/> or
/// <see cref="ConfigurationScopes.Workspace"/>. It must match the kind of owner that contributes the page.
/// </param>
public sealed record ConfigurationSpec(string Id, string Title, string ReadAction, string SaveAction, ConfigurationField[] Fields,
    string Scope = ConfigurationScopes.Installation);

/// <summary>Lets the shared form render the owner field controls and constraints.</summary>
/// <param name="Id">Field identity; the member name of its value in the page values.</param>
/// <param name="Label">Display label.</param>
/// <param name="Editor">
/// How the form edits the value: <c>url</c>, <c>multiline</c>, <c>status</c>, <c>toggle</c> or <c>folder</c>. A
/// <c>folder</c> is a text input for a folder on the Epic host, with a way to browse for it.
/// </param>
/// <param name="ReadOnly">True when the field only shows a value and is not saved.</param>
/// <param name="MaximumLength">Longest accepted text in characters, or null when the owner sets no limit.</param>
public sealed record ConfigurationField(string Id, string Label, string Editor, bool ReadOnly = false, int? MaximumLength = null);

/// <summary>Names whose settings a page holds.</summary>
public static class ConfigurationScopes
{
    /// <summary>One set of values for the whole installation.</summary>
    public const string Installation = "installation";

    /// <summary>One set of values per workspace. Reading and saving name the workspace.</summary>
    public const string Workspace = "workspace";
}
