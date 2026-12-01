using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer evidence through the MCP capability boundary.
/// </summary>
[McpServerToolType]
internal sealed class DesignerEvidenceTools(IDesignerEvidence service, ICapabilityAuthorization authorization)
{
    private const string GitCodeInspectName = "designer_git_code_inspect";

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", GitCodeInspectName)
    ];

    /// <summary>
    /// Previews verified file ranges before the reviewer records an assessment.
    /// </summary>
    [McpServerTool(Name = GitCodeInspectName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Previews file or ZIP-entry line ranges at the pinned head. Set archiveEntryPath in a range to select text inside a package.")]
    public Task<CallToolResult> InspectCodeAsync(InspectGitCode request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () => service.InspectCodeAsync(request, cancellationToken));
}
