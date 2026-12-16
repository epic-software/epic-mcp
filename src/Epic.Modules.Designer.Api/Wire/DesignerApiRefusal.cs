namespace Epic.Modules.Designer.Api.Wire;

/// <summary>
/// The body of an answer with status 400 or 409: the reason the service gave, in its own words.
/// </summary>
/// <remarks>
/// The reason names only what the caller sent and the model of the workspace of the route, which the caller may read.
/// An answer with status 404 has no body, so that it does not tell whether a hidden thing exists.
/// </remarks>
/// <param name="Message">The reason.</param>
internal sealed record DesignerApiRefusal(string Message);
