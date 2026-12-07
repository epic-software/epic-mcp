using System.Diagnostics;
using System.Text.RegularExpressions;
using Epic.Diagnostics;

namespace Epic.Infra.Git;

/// <summary>
/// Describes Git failures without exposing arguments, checkout paths, or raw stderr to an exporter.
/// </summary>
internal static partial class GitDiagnostics
{
    internal const int StandardErrorLimit = 2048;

    private static readonly ActivitySource s_source = new("Epic.Infra.Git");

    /// <summary>
    /// Starts a command activity named only by the verb the runner chose.
    /// </summary>
    internal static Activity? Start(string command)
    {
        Activity? activity = s_source.StartActivity("git " + command, ActivityKind.Internal);
        activity?.SetTag(OperationFailure.GitCommand, command);
        return activity;
    }

    /// <summary>
    /// Classifies the C locale messages Git emits for failures an operator can act on.
    /// </summary>
    internal static GitFailureReason Classify(string error)
    {
        if (error.Contains("detected dubious ownership in repository", StringComparison.Ordinal))
        {
            return GitFailureReason.DubiousOwnership;
        }

        if (error.Contains("not a git repository", StringComparison.OrdinalIgnoreCase))
        {
            return GitFailureReason.NotRepository;
        }

        if (error.Contains("unknown revision", StringComparison.OrdinalIgnoreCase)
            || error.Contains("bad revision", StringComparison.OrdinalIgnoreCase)
            || error.Contains("Needed a single revision", StringComparison.Ordinal)
            || error.Contains("bad object", StringComparison.OrdinalIgnoreCase))
        {
            return GitFailureReason.UnknownRevision;
        }

        if (error.Contains(".lock': File exists", StringComparison.Ordinal))
        {
            return GitFailureReason.LockFile;
        }

        return error.Contains("No such remote 'origin'", StringComparison.Ordinal)
            ? GitFailureReason.NoOrigin
            : GitFailureReason.Other;
    }

    /// <summary>
    /// Keeps Git's text on the local activity object, where a debug log can read it.
    /// </summary>
    internal static void RecordFailure(Activity? activity, GitFailureReason reason, int? exitCode = null,
        string? standardError = null, Exception? cause = null)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error);
        activity.SetTag(OperationFailure.GitReason, reason.ToString());
        activity.SetTag(OperationFailure.GitExitCode, exitCode);
        if (!string.IsNullOrEmpty(standardError))
        {
            activity.SetCustomProperty(OperationFailure.GitStandardError, MaskStandardError(standardError));
        }

        if (cause is not null)
        {
            OperationFailure.Describe(activity, cause);
        }
    }

    /// <summary>
    /// Masks URL credentials even when the capture ends halfway through a URL authority.
    /// </summary>
    internal static string MaskStandardError(string error)
    {
        int length = Math.Min(error.Length, StandardErrorLimit);
        string printable = string.Concat(error[..length].Where(character => !char.IsControl(character)));
        string masked = UserInfo().Replace(printable, "$1***@");
        return length == StandardErrorLimit ? PartialAuthority().Replace(masked, "$1***") : masked;
    }

    [GeneratedRegex(@"([A-Za-z][A-Za-z0-9+.-]*://)[^/@\s]+@", RegexOptions.CultureInvariant)]
    private static partial Regex UserInfo();

    [GeneratedRegex(@"([A-Za-z][A-Za-z0-9+.-]*://)[^/\s]+$", RegexOptions.CultureInvariant)]
    private static partial Regex PartialAuthority();
}

/// <summary>
/// Names failures independent of Git wording and the consumer's choice of accepted exit codes.
/// </summary>
internal enum GitFailureReason
{
    None,
    DubiousOwnership,
    NotRepository,
    UnknownRevision,
    LockFile,
    NoOrigin,
    Timeout,
    NotStarted,
    OutputLimit,
    Other
}
