namespace Epic.Connectors.Ado.Work;

/// <summary>
/// The authoring format the Azure DevOps report supplies with its evidence.
/// </summary>
/// <remarks>
/// The report contract lets every source supply the format of its own evidence, independent of where a
/// dossier is stored. That is why this text lives with the Azure DevOps source.
/// </remarks>
internal static class WorkItemDossierTemplate
{
    /// <summary>
    /// The instructions for whoever writes the dossier. They keep unsupported claims out of it.
    /// </summary>
    internal const string Instructions = "Summarize the supplied work item evidence using dossierTemplate exactly. " +
        "Replace <title> and write the executive summary. Preserve all headings and table columns. " +
        "Include acceptance criteria and test coverage where supported. Use N/A in Page " +
        "for unpaginated work items, and Not stated for unknown validity or roles. Cite work item URLs in " +
        "Sourced? and relevant evidence cells. " +
        "Do not invent facts, people, opinions, page numbers or test results. Keep empty tables when no evidence supports rows.";

    /// <summary>
    /// The dossier with empty sections, so that missing evidence does not ask for invented rows.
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
