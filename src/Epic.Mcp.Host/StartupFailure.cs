using Epic.Mcp.Hosting;

namespace Epic.Mcp.Host;

/// <summary>
/// Shows the cause of an early failure before a host logger may be available.
/// </summary>
internal static class StartupFailure
{
    private const int MaximumDepth = 8;
    private const int MaximumLineLength = 500;
    private static readonly string[] s_secretVariables = ["EPIC_GITHUB_TOKEN", "EPIC_ADO_PAT", "MCP_UI_TOKEN"];

    /// <summary>
    /// Keeps the diagnostic code on the first line and gives each inner cause one bounded line.
    /// </summary>
    internal static string Format(Exception error) => Format(error, Environment.GetEnvironmentVariable);

    /// <summary>
    /// Masks the configured secrets using the supplied environment reader.
    /// </summary>
    internal static string Format(Exception error, Func<string, string?> readEnvironmentVariable)
    {
        string[] secrets = [.. s_secretVariables.Select(readEnvironmentVariable)
            .OfType<string>().Where(secret => secret.Length != 0).OrderByDescending(secret => secret.Length)];
        string outer = error is ModuleException
            ? error.Message
            : $"MOD020: Host composition failed ({error.GetType().Name}).";
        var lines = new List<string> { Redact(outer, secrets) };
        Exception? cause = error.InnerException;
        for (int depth = 1; cause is not null && depth <= MaximumDepth; depth++, cause = cause.InnerException)
        {
            string message = Redact(cause.Message, secrets);
            int end = message.AsSpan().IndexOfAny('\r', '\n');
            ReadOnlySpan<char> firstLine = (end < 0 ? message.AsSpan() : message.AsSpan(0, end)).Trim();
            string line = firstLine.IsEmpty
                ? $"  caused by {cause.GetType().Name}."
                : $"  caused by {cause.GetType().Name}: {firstLine}";
            if (line.Length > MaximumLineLength || (depth == MaximumDepth && cause.InnerException is not null))
            {
                line = string.Concat(line.AsSpan(0, Math.Min(line.Length, MaximumLineLength - 3)), "...");
            }

            lines.Add(line);
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string Redact(string message, string[] secrets)
    {
        foreach (string secret in secrets)
        {
            message = message.Replace(secret, "***", StringComparison.Ordinal);
        }

        return message;
    }
}
