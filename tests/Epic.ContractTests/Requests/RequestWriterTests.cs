using System.Text.Json;
using Epic.Infra.Sqlite;
using Epic.Requests;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.ContractTests.Requests;

/// <summary>
/// Checks the one order in which the write of a typed request runs, with a module that has one table.
/// </summary>
[Property("Requirement", "request-pipeline")]
public sealed class RequestWriterTests : IDisposable
{
    private const string Address = "epic://thing/one";
    private static readonly Guid s_workspace = new("50000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset s_now = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);

    private readonly TemporaryDirectory _directory = new();
    private readonly List<string> _steps = [];
    private readonly Things _things;
    private readonly RequestWriter<ThingsContext> _sut;

    /// <summary>
    /// Creates a database with the table of requests and the table of the module.
    /// </summary>
    public RequestWriterTests()
    {
        _things = new(Path.Combine(_directory.Path, "requests.db"));
        using ThingsContext db = _things.CreateDbContext();
        db.Database.EnsureCreated();
        _sut = new(new(_things, QueryTrackingBehavior.NoTracking), new FixedClock());
    }

    /// <summary>
    /// Removes the database.
    /// </summary>
    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }

    [Test]
    public async Task Write_ANewRequest_RunsEveryStepInOrderAndKeepsTheEffectWithItsRow()
    {
        // Act
        RequestWrite<string> result = Write(Request());

        // Assert
        await Assert.That(result).IsTypeOf<RequestWrite<string>.Committed>().And.Satisfies(static committed => !committed!.Repeated);
        await Assert.That(string.Join(", ", _steps)).IsEqualTo("workspace, trace, stage, budget");
        using ThingsContext db = _things.CreateDbContext();
        await Assert.That(db.Things.Count()).IsEqualTo(1);
        string row = db.Database.SqlQueryRaw<string>("SELECT WorkspaceId || ' ' || Type || ' ' || CommittedAt AS Value FROM Requests").Single();
        await Assert.That(row).IsEqualTo($"{s_workspace.ToString("D").ToUpperInvariant()} makeThing {s_now:yyyy-MM-dd HH:mm:sszzz}");
    }

    /// <summary>
    /// A call that was given up before the write began reaches no step.
    /// </summary>
    [Test]
    public async Task Write_ThatWasCancelled_RunsNoStep()
    {
        // Act
        Action act = () => Write(Request(), cancellationToken: new(canceled: true));

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(_steps).IsEmpty();
    }

    /// <summary>
    /// A repeat answers with what the first send made. It reaches neither the rules nor the budget.
    /// </summary>
    [Test]
    public async Task Write_TheSameRequestAgain_AnswersFromTheRowAndDrawsNoBudget()
    {
        // Arrange
        Write(Request());
        _steps.Clear();

        // Act
        RequestWrite<string> result = Write(Request());

        // Assert
        await Assert.That(result).IsTypeOf<RequestWrite<string>.Committed>().And.Satisfies(static committed => committed!.Repeated);
        await Assert.That(string.Join(", ", _steps)).IsEqualTo("workspace, trace");
        await Assert.That(ThingsAndRows()).IsEqualTo((1, 1));
    }

    /// <summary>
    /// The limit of the operator comes first, so a caller does not learn whether the ID was used in a workspace that is
    /// not served here.
    /// </summary>
    [Test]
    public async Task Write_InAWorkspaceThatIsNotServed_IsRefusedBeforeTheLookForAnEarlierRequest()
    {
        // Arrange
        Write(Request());
        _steps.Clear();

        // Act
        Action act = () => Write(Request(), workspace: static () => throw new NotServed());

        // Assert
        await Assert.That(act).Throws<NotServed>();
        await Assert.That(_steps).IsEmpty();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Write_WithAnIdThatWasUsed_IsRefusedBeforeTheRules(bool byAnotherRequest)
    {
        // Arrange
        if (byAnotherRequest)
        {
            Write(Request());
            _steps.Clear();
        }

        // Act
        RequestWrite<string> result = Write(Request() with { Fingerprint = "other" }, trace: new(null, IsTaken: !byAnotherRequest));

        // Assert
        await Assert.That(result).IsTypeOf<RequestWrite<string>.Reused>();
        await Assert.That(string.Join(", ", _steps)).IsEqualTo("workspace, trace");
    }

    /// <summary>
    /// A refusal of the module drops what it staged, and costs no budget.
    /// </summary>
    [Test]
    public async Task Write_ThatTheModuleRefuses_KeepsNothingAndDrawsNoBudget()
    {
        // Act
        RequestWrite<string> result = Write(Request(), refusal: "The thing is there already.");

        // Assert
        await Assert.That(result).IsEqualTo(new RequestWrite<string>.Refused("The thing is there already."));
        await Assert.That(string.Join(", ", _steps)).IsEqualTo("workspace, trace, stage");
        await Assert.That(ThingsAndRows()).IsEqualTo((0, 0));
    }

    [Test]
    public async Task Write_WithASpentBudget_KeepsNothing()
    {
        // Act
        Action act = () => Write(Request(), budget: new(static () => throw new Spent()));

        // Assert
        await Assert.That(act).Throws<Spent>();
        await Assert.That(ThingsAndRows()).IsEqualTo((0, 0));
    }

    /// <summary>
    /// A kept receipt is only answered again when it names what the module knows that the request made.
    /// </summary>
    /// <param name="kind">The kind of effect the module expects.</param>
    /// <param name="address">The address the module expects, or <see langword="null"/> when it knows of no effect.</param>
    [Test]
    [Arguments("created", "epic://thing/two")]
    [Arguments("revised", Address)]
    [Arguments("created", null)]
    public async Task Write_ARepeatWhoseReceiptNamesAnotherThing_IsDamaged(string kind, string? address)
    {
        // Arrange
        Write(Request());

        // Act
        RequestWrite<string> result = Write(Request(), trace: new(address is null ? null : [new(kind, address)]));

        // Assert
        await Assert.That(result).IsEqualTo(new RequestWrite<string>.Damaged(null));
    }

    [Test]
    public async Task Write_ARepeatChecksEveryEffectInOrderWithoutChargingAgain()
    {
        RequestEffect first = new("created", Address);
        RequestEffect second = new("created", "epic://thing/two");
        RequestMade made = new([first, second], "Two things made.");

        RequestWrite<string> initial = _sut.Write<string>(Request(), RequestBudget.None, () => s_workspace,
            static _ => new(null), db =>
            {
                db.Things.AddRange(new Thing { Name = "one" }, new Thing { Name = "two" });
                return new RequestStaging<string>.Staged(made);
            }, static (_, _) => null, default);

        await Assert.That(initial).IsEqualTo(new RequestWrite<string>.Committed(made, Repeated: false));
        RequestWrite<string> repeat = Write(Request(), trace: new([first, second]));
        var committed = (RequestWrite<string>.Committed)repeat;
        await Assert.That(committed.Repeated).IsTrue();
        await Assert.That(committed.Made.ToJson()).IsEqualTo(made.ToJson());
        await Assert.That(Write(Request(), trace: new([first, first]))).IsEqualTo(new RequestWrite<string>.Damaged(null));
        await Assert.That(Write(Request(), trace: new([first]))).IsEqualTo(new RequestWrite<string>.Damaged(null));
        await Assert.That(Write(Request(), trace: new([second, first]))).IsEqualTo(new RequestWrite<string>.Damaged(null));
        await Assert.That(_steps.Contains("budget")).IsFalse();
        await Assert.That(ThingsAndRows()).IsEqualTo((2, 1));
    }

    [Test]
    public async Task Write_ARepeatWhoseReceiptCannotBeRead_IsDamagedWithItsCause()
    {
        // Arrange
        Write(Request());
        using (ThingsContext db = _things.CreateDbContext())
        {
            db.Database.ExecuteSqlRaw("UPDATE Requests SET ReceiptJson = '[]'");
        }

        // Act
        RequestWrite<string> result = Write(Request());

        // Assert
        await Assert.That(result).IsTypeOf<RequestWrite<string>.Damaged>().And.Satisfies(static damaged => damaged!.Cause is not null);
    }

    [Test]
    public async Task WriteAsync_ANewRequest_RunsEveryStepInOrderAndKeepsTheEffectWithItsRow()
    {
        // Act
        RequestWrite<string> result = await WriteAsync(Request());

        // Assert
        await Assert.That(result).IsTypeOf<RequestWrite<string>.Committed>().And.Satisfies(static committed => !committed!.Repeated);
        await Assert.That(string.Join(", ", _steps)).IsEqualTo("workspace, trace, stage, budget");
        await Assert.That(ThingsAndRows()).IsEqualTo((1, 1));
    }

    /// <summary>
    /// The limit of the operator comes first in the awaited write too, so a caller does not learn whether the ID was
    /// used in a workspace that is not served here.
    /// </summary>
    [Test]
    public async Task WriteAsync_InAWorkspaceThatIsNotServed_IsRefusedBeforeTheLookForAnEarlierRequest()
    {
        // Arrange
        await WriteAsync(Request());
        _steps.Clear();

        // Act
        Func<Task> act = () => WriteAsync(Request(), workspace: static () => throw new NotServed());

        // Assert
        await Assert.That(act).ThrowsExactly<NotServed>();
        await Assert.That(_steps).IsEmpty();
    }

    /// <summary>
    /// A budget that is spent drops what the awaited stage saved inside the transaction of the write.
    /// </summary>
    [Test]
    public async Task WriteAsync_WithASpentBudget_DropsWhatTheStageSaved()
    {
        // Act
        Func<Task> act = () => WriteAsync(Request(), budget: new(static () => throw new Spent()));

        // Assert
        await Assert.That(act).ThrowsExactly<Spent>();
        await Assert.That(string.Join(", ", _steps)).IsEqualTo("workspace, trace, stage");
        await Assert.That(ThingsAndRows()).IsEqualTo((0, 0));
    }

    /// <summary>
    /// Without a trace of the module, the kept receipt answers a repeat as it is, and the rules and the budget are not
    /// reached.
    /// </summary>
    [Test]
    public async Task WriteAsync_TheSameRequestAgainWithoutATrace_AnswersTheKeptReceiptAndDrawsNoBudget()
    {
        // Arrange
        await WriteAsync(Request(), traced: false);
        _steps.Clear();

        // Act
        RequestWrite<string> result = await WriteAsync(Request(), traced: false);

        // Assert
        var repeat = (RequestWrite<string>.Committed)result;
        await Assert.That((repeat.Repeated, repeat.Made.ToJson())).IsEqualTo((true, new RequestMade([new("created", Address)], "One thing made.").ToJson()));
        await Assert.That(string.Join(", ", _steps)).IsEqualTo("workspace");
        await Assert.That(ThingsAndRows()).IsEqualTo((1, 1));
    }

    /// <summary>
    /// Without a trace of the module, an ID that the record keeps for other content is reused.
    /// </summary>
    [Test]
    public async Task WriteAsync_AnIdUsedForOtherContentWithoutATrace_IsReused()
    {
        // Arrange
        await WriteAsync(Request(), traced: false);
        _steps.Clear();

        // Act
        RequestWrite<string> result = await WriteAsync(Request() with { Fingerprint = "other" }, traced: false);

        // Assert
        await Assert.That(result).IsTypeOf<RequestWrite<string>.Reused>();
        await Assert.That(string.Join(", ", _steps)).IsEqualTo("workspace");
        await Assert.That(ThingsAndRows()).IsEqualTo((1, 1));
    }

    [Test]
    public async Task WriteAsync_ARepeatWhoseReceiptCannotBeRead_IsDamagedWithItsCause()
    {
        // Arrange
        await WriteAsync(Request(), traced: false);
        using (ThingsContext db = _things.CreateDbContext())
        {
            db.Database.ExecuteSqlRaw("UPDATE Requests SET ReceiptJson = '[]'");
        }

        // Act
        RequestWrite<string> result = await WriteAsync(Request(), traced: false);

        // Assert
        await Assert.That(result).IsTypeOf<RequestWrite<string>.Damaged>().And.Satisfies(static damaged => damaged!.Cause is JsonException);
    }

    private static RequestEntry Request() =>
        new(new("50000000-0000-0000-0000-000000000002"), "makeThing", 1, "fingerprint", "epic://thing", new(RequestDoor.ModelTool, null), false);

    // The awaited write. Its stage saves inside the transaction of the write, as an awaited module may.
    private Task<RequestWrite<string>> WriteAsync(RequestEntry request, Func<Guid?>? workspace = null, bool traced = true, RequestBudget? budget = null)
    {
        Func<ThingsContext, RequestTrace> trace = _ =>
        {
            _steps.Add("trace");
            return new([new("created", Address)]);
        };
        return _sut.WriteAsync<string>(request, budget ?? new(() => _steps.Add("budget")), workspace ?? (() =>
        {
            _steps.Add("workspace");
            return s_workspace;
        }), traced ? trace : null, async db =>
        {
            _steps.Add("stage");
            db.Things.Add(new() { Name = "one" });
            await db.SaveChangesAsync();
            return new RequestStaging<string>.Staged(new([new("created", Address)], "One thing made."));
        }, static (_, _) => null, CancellationToken.None);
    }

    private RequestWrite<string> Write(RequestEntry request, Func<Guid?>? workspace = null, RequestTrace? trace = null, string? refusal = null,
        RequestBudget? budget = null, CancellationToken cancellationToken = default) => _sut.Write<string>(request, budget ?? new(() => _steps.Add("budget")), workspace ?? (() =>
        {
            _steps.Add("workspace");
            return s_workspace;
        }), _ =>
        {
            _steps.Add("trace");
            return trace ?? new([new("created", Address)]);
        }, db =>
        {
            _steps.Add("stage");
            db.Things.Add(new() { Name = "one" });
            return refusal is null
                ? new RequestStaging<string>.Staged(new([new("created", Address)], "One thing made."))
                : new RequestStaging<string>.Refused(refusal);
        }, static (_, _) => null, cancellationToken);

    private (int Things, int Rows) ThingsAndRows()
    {
        using ThingsContext db = _things.CreateDbContext();
        return (db.Things.Count(), Rows(db));
    }

    private static int Rows(ThingsContext db) => db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM Requests").Single();

    private sealed class NotServed : Exception;

    private sealed class Spent : Exception;

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => s_now;
    }

    private sealed class Thing
    {
        public int Id { get; init; }

        public required string Name { get; init; }
    }

    private sealed class ThingsContext(DbContextOptions<ThingsContext> options) : DbContext(options)
    {
        public DbSet<Thing> Things => Set<Thing>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => RequestLedger.Configure(modelBuilder);
    }

    private sealed class Things(string path) : IDbContextFactory<ThingsContext>
    {
        public ThingsContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<ThingsContext>().UseSqlite($"Data Source={path}").Options);
    }
}
