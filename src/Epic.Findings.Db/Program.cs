using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Infra.Sql.Legacy;

const string usage = """
    Usage:
      Epic.Findings.Db [database-path]
      Epic.Findings.Db import-workspaces <workspaces.json> <organization-guid> [--apply]
      Epic.Findings.Db list-workspaces <organization-guid>
      Epic.Findings.Db import-pr-finding <finding.json> <pull-request.json>
      Epic.Findings.Db import-pr-flags <flags-directory> <pull-request.json>
    The default database is %LOCALAPPDATA%\Epic\epic.db. EPIC_DATABASE overrides it.
    """;
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(usage);
    return 0;
}

using var stopping = new CancellationTokenSource();
ConsoleCancelEventHandler onCancel = (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    stopping.Cancel();
};
Console.CancelKeyPress += onCancel;
try
{
    if (args.FirstOrDefault() == "import-pr-flags")
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine(usage);
            return 2;
        }
        var count = await LegacyPullRequestFlagImport.ApplyAsync(EpicDatabase.ResolvePath(), args[1], args[2], stopping.Token);
        Console.WriteLine($"Imported or verified {count} Flags.");
        return 0;
    }

    if (args.FirstOrDefault() == "import-pr-finding")
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine(usage);
            return 2;
        }
        var id = await LegacyPullRequestFindingImport.ApplyAsync(EpicDatabase.ResolvePath(), args[1], args[2], stopping.Token);
        Console.WriteLine($"Imported or verified Finding {id}.");
        return 0;
    }

    if (args.FirstOrDefault() == "list-workspaces")
    {
        if (args.Length != 2 || !Guid.TryParse(args[1], out var organizationId) || organizationId == Guid.Empty)
        {
            Console.Error.WriteLine(usage);
            return 2;
        }

        var checkouts = await WorkspaceSqlQuery.ListAsync(EpicDatabase.ResolvePath(), organizationId, stopping.Token);
        foreach (var checkout in checkouts)
        {
            var member = checkout.RepositoryId is null ? "(empty)" : $"{checkout.CheckoutName} [{checkout.Origin}] {checkout.CheckoutPath}";
            Console.WriteLine($"{checkout.Code} | {checkout.Name} | {member}");
        }

        return 0;
    }

    if (args.FirstOrDefault() == "import-workspaces")
    {
        if (args.Length is < 3 or > 4 || !Guid.TryParse(args[2], out var organizationId)
            || organizationId == Guid.Empty || (args.Length == 4 && args[3] != "--apply"))
        {
            Console.Error.WriteLine(usage);
            return 2;
        }

        var import = await LegacyWorkspaceImport.ReadAsync(args[1], organizationId, stopping.Token);
        Console.WriteLine($"Validated {import.WorkspaceCount} workspaces, {import.RepositoryCount} repositories, and {import.RemoteCount} remote links.");
        if (args.Length == 4)
        {
            var path = EpicDatabase.ResolvePath();
            await import.ApplyAsync(path, stopping.Token);
            Console.WriteLine($"Imported workspaces into {path}");
        }
        return 0;
    }

    if (args.Length > 1 || args.FirstOrDefault()?.StartsWith('-') == true)
    {
        Console.Error.WriteLine(usage);
        return 2;
    }

    var databasePath = EpicDatabase.ResolvePath(args.FirstOrDefault());
    await EpicDatabaseMigrator.ApplyAsync(databasePath, stopping.Token);
    Console.WriteLine($"Epic database ready at {databasePath}");
    return 0;
}
catch (OperationCanceledException) when (stopping.IsCancellationRequested)
{
    Console.Error.WriteLine("Database operation cancelled.");
    return 130;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Database operation failed. {error.Message}");
    return 1;
}
finally
{
    Console.CancelKeyPress -= onCancel;
}
