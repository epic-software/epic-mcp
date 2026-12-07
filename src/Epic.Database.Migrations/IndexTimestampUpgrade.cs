using System.Globalization;
using System.Text.RegularExpressions;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Database.Migrations;

/// <summary>
/// Guards the revision rebuild and converts legacy Index instants without losing fractional ticks.
/// </summary>
internal static partial class IndexTimestampUpgrade
{
    private const string ConvertFunction = "epic_migration_index_utc_ticks";
    private static readonly (string Table, string Key)[] s_revisions =
    [
        ("IndexDossierRevisions", "RevisionId"),
        ("IndexRecordingRevisions", "RecordingRevisionId"),
        ("IndexStatementRevisions", "StatementRevisionId")
    ];

    /// <summary>
    /// Names every table whose unknown columns or objects would be lost in a rebuild.
    /// </summary>
    internal static IReadOnlySet<string> RebuiltTables { get; } = s_revisions.Select(revision => revision.Table).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Rejects objects the recorded source model does not know how to rebuild.
    /// </summary>
    internal static void VerifySourceObjects(SqliteTransaction writer, IReadOnlyList<MigrationCommand> sourceCommands,
        CancellationToken cancellationToken)
    {
        using var expected = new SqliteConnection("Data Source=:memory:;Pooling=False");
        expected.Open();
        using SqliteCommand create = expected.CreateCommand();
        foreach (MigrationCommand command in sourceCommands)
        {
            cancellationToken.ThrowIfCancellationRequested();
            create.CommandText = command.CommandText;
            create.ExecuteNonQuery();
        }

        Dictionary<(string Type, string Name), string> required = ReadObjects(expected, null, cancellationToken);
        Dictionary<(string Type, string Name), string> retained = ReadObjects(writer.Connection!, writer, cancellationToken);
        foreach (KeyValuePair<(string Type, string Name), string> entry in retained)
        {
            (string Type, string Name) key = entry.Key;
            if (!required.TryGetValue(key, out string? known) || !SameDefinition(key.Type, known, entry.Value))
            {
                throw new SqliteSchemaException($"Unexpected or incompatible Index schema object {key.Name}.");
            }
        }

        foreach ((string Type, string Name) key in required.Keys)
        {
            if (!retained.ContainsKey(key))
            {
                throw new SqliteSchemaException($"Missing Index schema object {key.Name}.");
            }
        }
    }

    /// <summary>
    /// Counts all rows before and after the rebuild under the same writer lock.
    /// </summary>
    internal static long[] ReadCounts(SqliteTransaction writer, CancellationToken cancellationToken)
    {
        using SqliteCommand command = writer.Connection!.CreateCommand();
        command.Transaction = writer;
        return s_revisions.Select(revision =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            command.CommandText = $"""SELECT count(*) FROM "{revision.Table}" """;
            return (long)command.ExecuteScalar()!;
        }).ToArray();
    }

    /// <summary>
    /// Converts the timestamp projection while the legacy columns and original identities are still available.
    /// </summary>
    internal static void ConvertTimestamps(SqliteTransaction writer, CancellationToken cancellationToken)
    {
        SqliteConnection connection = writer.Connection!;
        connection.CreateFunction<string, string, string, long>(ConvertFunction, static (table, id, value) =>
            LegacyTimestamp().IsMatch(value)
                && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset timestamp)
                ? timestamp.UtcTicks
                : throw new InvalidDataException($"Legacy Index timestamp in {table} for revision {id} could not be read."));
        try
        {
            using SqliteCommand command = connection.CreateCommand();
            command.Transaction = writer;
            foreach ((string table, string key) in s_revisions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                command.CommandText = $"""
                    UPDATE "{table}"
                    SET "CreatedAtUtc" = {ConvertFunction}('{table}', "{key}", "CreatedAtUtc")
                    WHERE "CreatedAtUtc" IS NOT NULL;
                    """;
                command.ExecuteNonQuery();
            }
        }
        finally
        {
            connection.CreateFunction<string, string, string, long>(ConvertFunction, null);
        }
    }

    private static Dictionary<(string Type, string Name), string> ReadObjects(SqliteConnection connection,
        SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT type, name, tbl_name, sql FROM sqlite_schema WHERE sql IS NOT NULL";
        using SqliteDataReader reader = command.ExecuteReader();
        var objects = new Dictionary<(string Type, string Name), string>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            string type = reader.GetString(0);
            string sql = reader.GetString(3);
            if (RebuiltTables.Contains(reader.GetString(2))
                || (type is "view" or "trigger" && ReferencesRebuiltTable(sql)))
            {
                objects.Add((type, reader.GetString(1)), sql);
            }
        }

        return objects;
    }

    private static bool SameDefinition(string type, string expected, string actual) => type == "table"
        ? TableClauses(expected).SequenceEqual(TableClauses(actual))
        : SchemaTokens(expected).SequenceEqual(SchemaTokens(actual));

    // The provider can append constraints or columns in a different order when it rebuilds a table.
    private static IEnumerable<string> TableClauses(string sql)
    {
        string[] tokens = SchemaTokens(sql);
        var clauses = new List<string>();
        int depth = 1;
        int start = Array.IndexOf(tokens, "(") + 1;
        for (int i = start; i < tokens.Length; i++)
        {
            string token = tokens[i];
            if (token == "(")
            {
                depth++;
            }
            else if (token == ")")
            {
                depth--;
            }

            if ((token == "," && depth == 1) || depth == 0)
            {
                clauses.Add(string.Join(' ', tokens[start..i]));
                start = i + 1;
            }

            if (depth == 0)
            {
                // A table-level option such as STRICT also changes the schema being rebuilt.
                clauses.Add(string.Join(' ', tokens[start..]));
                break;
            }
        }

        return clauses.Order(StringComparer.Ordinal);
    }

    private static bool ReferencesRebuiltTable(string sql)
    {
        string[] tokens = SchemaTokens(sql);
        var sourceLists = new Stack<bool>();
        bool inSourceList = false;
        bool expectTable = false;
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i].ToUpperInvariant();
            if (token == "(")
            {
                sourceLists.Push(inSourceList);
                inSourceList = expectTable && inSourceList;
                continue;
            }
            if (token == ")")
            {
                inSourceList = sourceLists.Pop();
                expectTable = false;
                continue;
            }
            if (expectTable && token is not ("OR" or "ROLLBACK" or "ABORT" or "REPLACE" or "FAIL" or "IGNORE"))
            {
                if (i + 2 < tokens.Length && tokens[i + 1] == ".")
                {
                    i += 2;
                }
                string name = tokens[i];
                if (name.Length > 1 && name[0] is '\'' or '"' or '[' or '`')
                {
                    name = name[1..^1];
                }
                if (RebuiltTables.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            bool from = token == "FROM" && !(i > 0 && tokens[i - 1].Equals("DISTINCT", StringComparison.OrdinalIgnoreCase));
            inSourceList = from || (inSourceList && token is not ("WHERE" or "GROUP" or "HAVING" or "WINDOW" or "ORDER"
                or "LIMIT" or "UNION" or "EXCEPT" or "INTERSECT" or "RETURNING" or ";"));
            expectTable = from || token is "JOIN" or "INTO" or "UPDATE"
                || (inSourceList && token == ",") || (expectTable && token is "OR" or "ROLLBACK" or "ABORT" or "REPLACE" or "FAIL" or "IGNORE");
        }

        return false;
    }

    private static string[] SchemaTokens(string sql) =>
        SchemaToken().Matches(sql.TrimEnd(';')).Where(match => !match.Groups["comment"].Success)
            .Select(match => match.Value).ToArray();

    [GeneratedRegex(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}[T ][0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?: ?(?:Z|[+-][0-9]{2}:?[0-9]{2}))?\z", RegexOptions.CultureInvariant)]
    private static partial Regex LegacyTimestamp();

    [GeneratedRegex("""(?<comment> -- [^\r\n]* | /\* [\s\S]*? \*/ ) | ' (?: [^'] | '' )* ' | " (?: [^"] | "" )* " | \[ [^\]]* \] | ` (?: [^`] | `` )* ` | \w+ | [^\s]""",
        RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex SchemaToken();
}
