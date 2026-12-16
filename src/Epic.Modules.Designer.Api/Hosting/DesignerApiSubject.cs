namespace Epic.Modules.Designer.Api.Hosting;

/// <summary>
/// Names the signed-in person of a request, as the host knows the person. A typed request records it as its asker.
/// </summary>
/// <param name="Of">Reads the subject from the services of the request.</param>
internal sealed record DesignerApiSubject(Func<IServiceProvider, string> Of);
