namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Keeps ADO evidence authoring rules with the report source, independent of its storage destination.
/// </summary>
internal static class WorkItemDossierTemplate
{
    /// <summary>
    /// Keeps unsupported claims out of the authored report.
    /// </summary>
    internal const string Instructions = "Summarize the supplied work item evidence using dossierTemplate exactly. " +
        "Replace <title> and write the executive summary. Preserve all headings and table columns. " +
        "Include acceptance criteria and test coverage where supported. Use N/A in Page " +
        "for unpaginated work items, and Not stated for unknown validity or roles. Cite work item URLs in " +
        "Sourced? and relevant evidence cells. " +
        "Do not invent facts, people, opinions, page numbers or test results. Keep empty tables when no evidence supports rows.";

    /// <summary>
    /// Gives the author empty sections so missing evidence does not require invented rows.
    /// </summary>
    internal static string Markdown { get; } = """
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
        """.ReplaceLineEndings("\r\n");
}
