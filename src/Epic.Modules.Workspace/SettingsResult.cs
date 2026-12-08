using System.ComponentModel;
using System.Text.Json;
using Epic.Configuration;

namespace Epic.Modules.Workspace;

/// <summary>
/// Declares what settings_pages_list returns: the settings pages the caller may read.
/// </summary>
/// <param name="Pages">Readable settings pages.</param>
internal sealed record SettingsPagesResult(
    [property: Description("Settings pages contributed by the enabled modules and connectors that the caller may read.")] IReadOnlyList<SettingsPageResult> Pages);

/// <summary>
/// Describes one settings page and its fields.
/// </summary>
/// <param name="Id">Page identity.</param>
/// <param name="Title">Display title.</param>
/// <param name="ReadAction">Capability that reads the page.</param>
/// <param name="SaveAction">Capability that saves the page.</param>
/// <param name="Fields">Fields of the page.</param>
/// <param name="Scope">Whose settings the page holds.</param>
internal sealed record SettingsPageResult(
    [property: Description("ID of the page. Pass it as pageId to settings_page_get and settings_page_save.")] string Id,
    [property: Description("Title of the page as the view shows it.")] string Title,
    [property: Description("Capability action that reading the page requires.")] string ReadAction,
    [property: Description("Capability action that saving the page requires.")] string SaveAction,
    [property: Description("Fields of the page in display order.")] IReadOnlyList<SettingsFieldResult> Fields,
    [property: Description("Whose settings the page holds: installation or workspace. A workspace page has values per workspace, so settings_page_get and settings_page_save need workspaceId for it.")] string Scope)
{
    /// <summary>
    /// Projects a page specification.
    /// </summary>
    /// <param name="page">The specification the page owner published.</param>
    /// <returns>The page as the Settings view reads it.</returns>
    internal static SettingsPageResult From(ConfigurationSpec page) =>
        new(page.Id, page.Title, page.ReadAction, page.SaveAction,
            [.. page.Fields.Select(field => new SettingsFieldResult(field.Id, field.Label, field.Editor, field.ReadOnly, field.MaximumLength))],
            page.Scope);
}

/// <summary>
/// Describes one field of a settings page.
/// </summary>
/// <param name="Id">Field identity.</param>
/// <param name="Label">Display label.</param>
/// <param name="Editor">Editor kind.</param>
/// <param name="ReadOnly">True when the field cannot be saved.</param>
/// <param name="MaximumLength">Longest accepted text.</param>
internal sealed record SettingsFieldResult(
    [property: Description("ID of the field; the member name of its value in the page values.")] string Id,
    [property: Description("Label of the field as the view shows it.")] string Label,
    [property: Description("How the view edits the value: url, multiline, status, toggle or folder. A folder is the path of a folder on the Epic host.")] string Editor,
    [property: Description("True when the field only shows a value and is not saved.")] bool ReadOnly,
    [property: Description("Longest text the field accepts, in characters; null when the owner sets no limit.")] int? MaximumLength);

/// <summary>
/// Declares what settings_page_get and settings_page_save return: the page's values as its owner stores them.
/// </summary>
/// <remarks>
/// Each page owner defines its own members, so the output schema is an object of named values; the field IDs of
/// the page in settings_pages_list name them. The type only declares that schema; the tools return the owner's
/// JSON unchanged.
/// </remarks>
[Description("Values of one settings page, one member per field ID from settings_pages_list.")]
internal sealed class SettingsValuesResult : Dictionary<string, JsonElement>;
