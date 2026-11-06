namespace Epic.Mcp;

/// <summary>
/// Shares the agent document format across independently loaded Workspace and Index modules.
/// </summary>
public static class WorkItemDossierContract
{
    /// <summary>
    /// Identifies the Index operation that admits a completed dossier document.
    /// </summary>
    public const string SaveToolName = "index_work_item_dossier_save";

    /// <summary>
    /// Preserves the requested headings and table schemas for generation and admission.
    /// </summary>
    public const string Template = """
        # Dossier: <title>

        ## Executive summary

        ## Facts
        | Id | Claim | Value | Valid for | Page | Sourced? |
        | --- | --- | --- | --- | --- | --- |

        # Requirements
        | Id | Claim | Value | Valid for | Page | Sourced? |
        | --- | --- | --- | --- | --- | --- |

        ## People
        | Name | Role and organization | What they did or said |
        | --- | --- | --- |

        ## Opinions
        | Holder | Position | Page |
        | --- | --- | --- |
        """;

    /// <summary>
    /// Keeps source evidence distinct from the agent's authored summary.
    /// </summary>
    public const string Instructions = "Summarize the complete work item evidence using dossierTemplate exactly. " +
        "Replace <title> and write the executive summary. Keep Facts, Requirements, People and Opinions separate. " +
        "Include acceptance criteria and test coverage where supported. Use N/A in Page for unpaginated work items, " +
        "and Not stated for unknown validity or roles. Cite work item URLs in Sourced? and relevant People or Opinions cells. " +
        "Do not invent facts, people, opinions, page numbers or test results. Keep empty tables when no evidence supports rows. " +
        "Use index_catalog to select the user's workspace, index and folder, then call " + SaveToolName +
        " to save the dossier as a document. Report its returned document ID after saving.";
}
