using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;

namespace Epic.Mcp;

/// <summary>
/// Lets each module contribute its own paragraph to the instructions the server sends every client.
/// </summary>
/// <remarks>
/// A module calls <see cref="AddServerInstructions"/> from <see cref="IMcpModule.ConfigureServices"/>. The host
/// configures the selected modules in dependency order and the options system applies the contributions in
/// registration order, so the paragraphs appear in module order whatever the selection is, and no module reads
/// or repeats another module's text. The instructions cost tokens in every session: a paragraph says when to
/// use the module's tools and in which order, and leaves what one tool does to that tool's description.
/// </remarks>
public static class ServerInstructions
{
    /// <summary>
    /// Separates the paragraphs of two modules with one blank line.
    /// </summary>
    public const string Separator = "\n\n";

    /// <summary>
    /// Appends one module's paragraph to the server instructions.
    /// </summary>
    /// <param name="services">The host-owned collection the module registers its services in.</param>
    /// <param name="paragraph">The module's guidance for a model, without leading or trailing blank lines.</param>
    /// <returns>The collection provided in <paramref name="services"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="paragraph"/> is null or blank.</exception>
    public static IServiceCollection AddServerInstructions(this IServiceCollection services, string paragraph)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(paragraph);
        string text = paragraph.Trim();
        return services.Configure<McpServerOptions>(options => options.ServerInstructions =
            string.IsNullOrWhiteSpace(options.ServerInstructions) ? text : options.ServerInstructions + Separator + text);
    }
}
