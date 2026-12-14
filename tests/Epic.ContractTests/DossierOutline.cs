using Epic.Index;

namespace Epic.ContractTests;

/// <summary>
/// One saved composition as a storage retains it, before the statements are expanded into its main page.
/// </summary>
internal sealed record DossierOutline(DossierEntry Dossier, string ExecutiveSummary, DossierPageSnapshot MainPage, DossierLink[] Subpages,
    DossierSource[] Sources, DossierStatementDraft[] Statements);
