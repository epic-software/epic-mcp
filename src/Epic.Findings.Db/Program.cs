using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;

const string usage = """
    Usage:
      Epic.Findings.Db [database-path]
      Epic.Findings.Db list-workspaces <organization-guid>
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
            var member = checkout.RepositoryId is null ? "(empty)" : $"{checkout.CheckoutName} [{checkout.Origin}] {checkout.RepositoryId} {checkout.CheckoutPath}";
            Console.WriteLine($"{checkout.Code} | {checkout.Name} | {member}");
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
