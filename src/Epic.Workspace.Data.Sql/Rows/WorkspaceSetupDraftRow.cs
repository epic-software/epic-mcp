namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Permits a setup request to register once, until the shared catalog's expiry time.
/// </summary>
internal sealed record WorkspaceSetupDraftRow(Guid DraftId, long ExpiresUtcTicks);
