using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Mcp;
using Epic.Requests;

namespace Epic.UnitTests;

/// <summary>
/// Verifies the pipeline of a typed request with a request type of its own: the order of the steps, the code, the
/// retry class and the outcome of each refusal, the receipt as text, the contract that the registry generates, the
/// states of a contract version, and what the registry refuses.
/// </summary>
/// <remarks>
/// Four things have no request type of a module to show them, so the request type of these tests does: a stale
/// precondition, a deprecated version that names its successor, a retired version that is refused with
/// <c>contract_retired</c>, and a request that is accepted with the handle of an operation.
/// </remarks>
[Property("Requirement", "request-pipeline")]
public sealed class RequestPipelineTests
{
    private const string Notebook = "epic://notes/main";
    private const string Catalogue = """{"address":"epic://contracts/notes","tool":"notes_change","requestTypes":[{"type":"notes.add_note","versions":[{"version":1,"state":"supported"}],"does":"Adds a note.","target":"notebook","permission":"notes.write"}]}""";
    private const string Contract = """{"type":"notes.add_note","version":1,"does":"Adds a note to a notebook.","target":"Address of the notebook.","preconditions":{"expectedRevision":"Optional. The revision the notebook must have."},"input":{"type":"object","properties":{"text":{"type":"string","description":"The note."},"tag":{"type":"string"},"lines":{"type":"array","items":{"type":"string"}}},"required":["text"],"additionalProperties":false},"example":{"type":"notes.add_note","version":1,"requestId":"11111111-1111-4111-8111-111111111111","target":"epic://notes/main","input":{"text":"Buy milk's worth of tests."}}}""";
    private static readonly Guid s_request = new("22222222-2222-4222-8222-222222222222");
    private static readonly RequestOrigin s_origin = new(RequestDoor.ModelTool);

    /// <summary>
    /// The registry writes the list of request types and each contract, and reads both by their address.
    /// </summary>
    [Test]
    public async Task Registry_PublishesTheCatalogueAndTheContractOfEachType()
    {
        // Arrange
        RequestRegistry<Notes> registry = Registry();

        // Act
        string? catalogue = RequestContracts.Read(registry, "notes_change", "epic://contracts/notes");
        string? contract = RequestContracts.Read(registry, "notes_change", "epic://contracts/notes.add_note/1");

        // Assert
        await Assert.That(catalogue).IsEqualTo(Catalogue);
        await Assert.That(contract).IsEqualTo(Contract);
        await Assert.That(RequestContracts.Read(registry, "notes_change", "epic://contracts/notes.add_note/2")).IsNull();
        await Assert.That(RequestContracts.Read(registry, "notes_change", "epic://contracts/notes.remove_note/1")).IsNull();
        await Assert.That(RequestContracts.Read(registry, "notes_change", "epic://notes/main")).IsNull();
        await Assert.That(registry.TypeNames).IsEquivalentTo(new[] { "notes.add_note" });
    }

    /// <summary>
    /// A kind of installation that a request type states no actions for does not offer the type, also not a retired
    /// version of it.
    /// </summary>
    [Test]
    public async Task Registry_LeavesOutATypeThatTheKindOfInstallationDoesNotOffer()
    {
        // Arrange
        var type = new AddNote { OfferedIn = InstallationKind.Standalone };

        // Act
        var connected = new RequestRegistry<Notes>("notes", InstallationKind.Connected, [new(type, Text())], [new("notes.add_note", 7)]);

        // Assert
        await Assert.That(connected.Requests).IsEmpty();
        await Assert.That(connected.VersionsOf("notes.add_note")).IsEmpty();
        await Assert.That(RequestContracts.Read(connected, "notes_change", "epic://contracts/notes.add_note/1")).IsNull();
    }

    /// <summary>
    /// A shared host offers a type that states actions for it, demands those actions, and names the shared kind in
    /// every capability check.
    /// </summary>
    [Test]
    public async Task SharedRegistry_OffersATypeWithItsOwnActions_AndChecksThemAsShared()
    {
        // Arrange
        var notes = new Notes();
        var caller = new Caller("notes.share");
        var type = new AddNote { OfferedIn = InstallationKind.Shared, Actions = ["notes.share"] };
        var shared = new RequestRegistry<Notes>("notes", InstallationKind.Shared, [new(type, Text())]);
        RequestPipeline<Notes> sut = Pipeline(registry: shared);

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(), new(RequestDoor.Http, "person-1"), caller, notes, CancellationToken.None);

        // Assert
        await Assert.That(shared.TypeNames).IsEquivalentTo(new[] { "notes.add_note" });
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Applied);
        await Assert.That(caller.Demanded).IsEquivalentTo(new[]
        {
            new CapabilityCheck("notes.share", Notebook, "notes.add_note", 1, InstallationKind.Shared, RequestDoor.Http)
        });
    }

    /// <summary>
    /// A shared host leaves out a type that states no actions for it, so a request for that type is refused as a
    /// type the installation does not offer.
    /// </summary>
    [Test]
    public async Task SharedRegistry_WithoutATypeThatSharedDoesNotOffer_RefusesItsRequestAsUnknown()
    {
        // Arrange
        var notes = new Notes();
        var caller = new Caller("notes.write");
        var records = new Records();
        var shared = new RequestRegistry<Notes>("notes", InstallationKind.Shared, [new(new AddNote { OfferedIn = InstallationKind.Standalone }, Text())]);
        RequestPipeline<Notes> sut = Pipeline(records, shared);

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(), new(RequestDoor.Http, "person-1"), caller, notes, CancellationToken.None);

        // Assert
        await Assert.That(shared.Requests).IsEmpty();
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.UnknownType);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(caller.Demanded).IsEmpty();
        await Assert.That(notes.Calls).IsEmpty();
        await Assert.That(records.Taken.Single().Type).IsEqualTo(RequestRecord.UnknownType);
    }

    /// <summary>
    /// The registry keeps copies of the dictionaries that a registration hands over. A caller that changes its own
    /// afterwards changes neither the contract nor the text that the registry gives out.
    /// </summary>
    [Test]
    public async Task Registry_KeepsWhatItRegistered_WhenTheCallerChangesItsDictionaries()
    {
        // Arrange
        var fields = new Dictionary<string, string> { ["text"] = "The note." };
        var preconditions = new Dictionary<string, string> { ["expectedRevision"] = "Optional. The revision the notebook must have." };
        var example = new Dictionary<string, string> { ["expectedRevision"] = "r1" };
        RequestText text = Text();
        var registry = new RequestRegistry<Notes>("notes", InstallationKind.Standalone,
            [new(new AddNote(), text with { Fields = fields, Preconditions = preconditions, Example = text.Example with { Preconditions = example } })]);
        string before = RequestContracts.Contract(registry.Requests.Single());

        // Act
        fields["text"] = "Another text.";
        preconditions.Clear();
        example["expectedRevision"] = "r2";
        string after = RequestContracts.Contract(registry.Requests.Single());

        // Assert
        RequestText kept = registry.Requests.Single().Text;
        await Assert.That(after).IsEqualTo(before);
        await Assert.That(kept.Fields["text"]).IsEqualTo("The note.");
        await Assert.That(kept.Preconditions.Keys).IsEquivalentTo(new[] { "expectedRevision" });
        await Assert.That(kept.Example.Preconditions["expectedRevision"]).IsEqualTo("r1");
    }

    /// <summary>
    /// Whoever reads the registry cannot change it through what it gives out: the list of requests, and the texts of
    /// a request, refuse a write also for a reader that asks them for their writable form.
    /// </summary>
    [Test]
    public async Task Registry_GivesOutCollectionsThatRefuseAWrite()
    {
        // Arrange
        RequestRegistry<Notes> registry = Registry();
        RegisteredRequest<Notes> request = registry.Requests.Single();

        // Act
        Action replace = () => ((IList<RegisteredRequest<Notes>>)registry.Requests)[0] = null!;
        Action clear = () => ((IDictionary<string, string>)request.Text.Preconditions).Clear();

        // Assert
        await Assert.That(replace).ThrowsExactly<NotSupportedException>();
        await Assert.That(clear).ThrowsExactly<NotSupportedException>();
        await Assert.That(registry.Requests.Single()).IsSameReferenceAs(request);
        await Assert.That(RequestContracts.Contract(request)).IsEqualTo(Contract);
    }

    /// <summary>
    /// The registry refuses a registration that would mislead a caller.
    /// </summary>
    /// <param name="fault">The fault of the registration.</param>
    [Test]
    [Arguments("module")]
    [Arguments("twice")]
    [Arguments("actions")]
    [Arguments("example")]
    [Arguments("example-target")]
    [Arguments("field")]
    [Arguments("precondition")]
    [Arguments("deprecated-without-successor")]
    [Arguments("retired-without-successor")]
    [Arguments("retired-and-served")]
    [Arguments("retired-unknown-type")]
    public async Task Registry_RefusesARegistrationThatWouldMisleadACaller(string fault)
    {
        // Arrange
        var type = new AddNote { Actions = fault == "actions" ? [] : ["notes.write"] };
        RequestText text = fault switch
        {
            "example" => Text() with { Example = new(s_request, Notebook, new AddNoteInput("")) { Preconditions = new Dictionary<string, string> { ["other"] = "x" } } },
            "example-target" => Text() with { Example = new(s_request, "epic://elsewhere", new AddNoteInput("x")) },
            "field" => Text() with { Fields = new Dictionary<string, string> { ["body"] = "No such field." } },
            "precondition" => Text() with { Preconditions = new Dictionary<string, string>() },
            _ => Text()
        };
        var registration = new RequestRegistration<Notes>(type, text) { Deprecated = fault == "deprecated-without-successor" };
        RequestRegistration<Notes>[] registrations = fault == "twice" ? [registration, registration] : [registration];
        RetiredContract[] retired = fault switch
        {
            // No supported version is newer than version 2, so nothing follows it.
            "retired-without-successor" => [new("notes.add_note", 2)],
            "retired-and-served" => [new("notes.add_note", 1)],
            "retired-unknown-type" => [new("notes.remove_note", 1)],
            _ => []
        };

        // Act
        Action act = () => _ = new RequestRegistry<Notes>(fault == "module" ? "letters" : "notes", InstallationKind.Standalone, registrations, retired);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
    }

    /// <summary>
    /// A deprecated version is still served and names the supported version that follows it: in the list of request
    /// types and in its own contract. A request in it is applied.
    /// </summary>
    [Test]
    public async Task DeprecatedVersion_IsServedAndNamesItsSuccessor()
    {
        // Arrange
        var notes = new Notes();
        RequestRegistry<Notes> registry = Versions();
        RequestPipeline<Notes> sut = Pipeline(registry: registry);

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(version: 2), s_origin, new Caller("notes.write"), notes, CancellationToken.None);
        string catalogue = RequestContracts.Catalogue(registry, "notes_change");
        string contract = RequestContracts.Read(registry, "notes_change", "epic://contracts/notes.add_note/2")!;

        // Assert
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Applied);
        await Assert.That(catalogue).Contains(
            """
            "versions":[{"version":1,"state":"retired","successor":"epic://contracts/notes.add_note/3"},{"version":2,"state":"deprecated","successor":"epic://contracts/notes.add_note/3"},{"version":3,"state":"supported"}]
            """);
        await Assert.That(contract).StartsWith(
            """{"type":"notes.add_note","version":2,"state":"deprecated","successor":"epic://contracts/notes.add_note/3","does":""");
        await Assert.That(RequestContracts.Read(registry, "notes_change", "epic://contracts/notes.add_note/3")!).DoesNotContain("\"state\"");
        await Assert.That(RequestContracts.Read(registry, "notes_change", "epic://contracts/notes.add_note/1")).IsNull();
    }

    /// <summary>
    /// A retired version is refused with <c>contract_retired</c> and the address of the contract that follows it,
    /// before anything is demanded of the caller. A version that never was is refused as unsupported.
    /// </summary>
    [Test]
    public async Task RetiredVersion_IsRefusedWithTheAddressOfItsSuccessor()
    {
        // Arrange
        var notes = new Notes();
        var caller = new Caller("notes.write");
        RequestPipeline<Notes> sut = Pipeline(registry: Versions());

        // Act
        RequestReceipt retired = await sut.RunAsync(Envelope(version: 1), s_origin, caller, notes, CancellationToken.None);
        RequestReceipt never = await sut.RunAsync(Envelope(version: 4), s_origin, caller, notes, CancellationToken.None);

        // Assert
        await Assert.That(retired.ToJson()).IsEqualTo(
            """{"type":"notes.add_note","version":1,"requestId":"22222222-2222-4222-8222-222222222222","outcome":"rejected","code":"contract_retired","retry":"fix_request","message":"This installation has retired that version of notes.add_note. The contract at epic://contracts/notes.add_note/3 follows it.","contract":"epic://contracts/notes.add_note/3","next":"Read the contract at epic://contracts/notes.add_note/3 and send the request in that version."}""");
        await Assert.That(never.Code).IsEqualTo(RequestCode.UnsupportedVersion);
        await Assert.That(never.Message).IsEqualTo("This installation does not offer notes.add_note in that version. It offers version 2, 3.");
        await Assert.That(never.Next).IsEqualTo("Read the contract at epic://contracts/notes.add_note/3 and send the request in that version.");
        await Assert.That(caller.Demanded).IsEmpty();
        await Assert.That(notes.Calls).IsEmpty();
    }

    /// <summary>
    /// A request of a type that completes as an operation is accepted with the handle of that operation, and its
    /// receipt names no effect. A type that completes in one commit cannot answer that.
    /// </summary>
    [Test]
    public async Task Request_ThatCompletesAsAnOperation_IsAcceptedWithAHandle()
    {
        // Arrange
        var notes = new Notes
        {
            Answer = new RequestResult.Accepted(new("operation-7", RequestOperationState.Working)) { Next = "Ask for the state of operation-7." }
        };
        var records = new Records();
        RequestPipeline<Notes> operation = Pipeline(records, new("notes", InstallationKind.Standalone,
            [new(new AddNote { CompletesAs = RequestCompletion.AsOperation }, Text())]));
        RequestPipeline<Notes> oneCommit = Pipeline();

        // Act
        RequestReceipt receipt = await operation.RunAsync(Envelope(), s_origin, new Caller("notes.write"), notes, CancellationToken.None);
        Func<Task> act = async () => await oneCommit.RunAsync(Envelope(), s_origin, new Caller("notes.write"), notes, CancellationToken.None);

        // Assert
        await Assert.That(receipt.Succeeded).IsTrue();
        await Assert.That(receipt.Failure).IsNull();
        await Assert.That(receipt.ToJson()).IsEqualTo(
            """{"type":"notes.add_note","version":1,"requestId":"22222222-2222-4222-8222-222222222222","outcome":"accepted","operation":{"id":"operation-7","state":"working"},"next":"Ask for the state of operation-7."}""");
        await Assert.That(records.Taken.Single().Outcome).IsEqualTo(RequestOutcome.Accepted);
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(Enum.GetValues<RequestOperationState>().Select(state => state.Name()))
            .IsEquivalentTo(new[] { "working", "input_required", "completed", "cancelled", "failed" });
    }

    /// <summary>
    /// Every refusal code has exactly one retry class, from the closed set of six, and every class is used.
    /// </summary>
    [Test]
    public async Task Codes_EachHaveOneRetryClass()
    {
        // Arrange
        string[] expected =
        [
            "already_exists=refresh",
            "budget_spent=wait",
            "cannot_ask=no_retry",
            "contract_retired=fix_request",
            "declined=no_retry",
            "head_changed=refresh",
            "invalid_arguments=fix_request",
            "invalid_input=fix_request",
            "invalid_target=fix_request",
            "not_allowed=after_permission",
            "not_found=refresh",
            "outcome_unknown=same_request",
            "request_id_reused=fix_request",
            "rule_violated=fix_request",
            "storage_unavailable=wait",
            "unknown_type=fix_request",
            "unsupported_version=fix_request"
        ];

        // Act
        string[] actual = [.. Enum.GetValues<RequestCode>().Select(code => $"{code.Name()}={code.Retry().Name()}").Order(StringComparer.Ordinal)];

        // Assert
        await Assert.That(string.Join("\n", actual)).IsEqualTo(string.Join("\n", expected));
        await Assert.That(Enum.GetValues<RequestRetry>().Select(retry => retry.Name()))
            .IsEquivalentTo(new[] { "fix_request", "refresh", "wait", "same_request", "after_permission", "no_retry" });
        await Assert.That(Enum.GetValues<RequestRetry>().Except(Enum.GetValues<RequestCode>().Select(code => code.Retry()))).IsEmpty();
    }

    /// <summary>
    /// A receipt states the retry class of its code, unless it names another: a request that was partly applied is not
    /// repeated as it was, whatever stopped it. A success states none.
    /// </summary>
    [Test]
    public async Task Receipt_StatesTheRetryClassOfItsCode_UnlessItNamesAnother()
    {
        // Arrange
        var refused = new RequestReceipt
        {
            Type = "notes.add_note",
            Version = 1,
            RequestId = s_request,
            Outcome = RequestOutcome.Rejected,
            Code = RequestCode.BudgetSpent
        };
        RequestReceipt partly = refused with { Outcome = RequestOutcome.PartlyApplied, Retry = RequestRetry.Refresh };

        // Act
        RequestReceipt applied = refused with { Outcome = RequestOutcome.Applied, Code = null };

        // Assert
        await Assert.That(refused.Retry).IsEqualTo(RequestRetry.Wait);
        await Assert.That(partly.Retry).IsEqualTo(RequestRetry.Refresh);
        await Assert.That(applied.Retry).IsNull();
        await Assert.That(partly.ToJson()).Contains("\"code\":\"budget_spent\",\"retry\":\"refresh\"");
    }

    /// <summary>
    /// The fingerprint of a request covers its type, its version, its target, its preconditions and its input, and
    /// not the request ID or the order of members. Absent preconditions count as none.
    /// </summary>
    [Test]
    public async Task Fingerprint_CoversTheContentAndNotTheRequestIdOrTheOrderOfMembers()
    {
        // Arrange
        const string Input = """{"text":"Remember","lines":["a","b"]}""";
        RequestEnvelope request = Envelope(input: Input);

        // Act
        string actual = RequestFingerprint.Of(request);

        // Assert
        await Assert.That(actual).Matches("^v1:[0-9A-F]{64}$");
        await Assert.That(RequestFingerprint.Of(Envelope(input: """{"lines":["a","b"],"text":"Remember"}"""))).IsEqualTo(actual);
        await Assert.That(RequestFingerprint.Of(Envelope(input: """{ "text" : "Remember", "lines" : [ "a", "b" ] }"""))).IsEqualTo(actual);
        await Assert.That(RequestFingerprint.Of(request with { RequestId = Guid.NewGuid() })).IsEqualTo(actual);
        await Assert.That(RequestFingerprint.Of(Envelope(input: Input, preconditions: "{}"))).IsEqualTo(actual);
        await Assert.That(RequestFingerprint.Of(Envelope(input: Input, preconditions: "null"))).IsEqualTo(actual);
        string[] others =
        [
            RequestFingerprint.Of(Envelope(input: """{"text":"Remember","lines":["b","a"]}""")),
            RequestFingerprint.Of(Envelope(input: """{"text":"remember","lines":["a","b"]}""")),
            RequestFingerprint.Of(request with { Version = 2 }),
            RequestFingerprint.Of(request with { Type = "notes.remove_note" }),
            RequestFingerprint.Of(request with { Target = "epic://notes/other" }),
            RequestFingerprint.Of(Envelope(input: Input, preconditions: """{"expectedRevision":"r1"}"""))
        ];
        await Assert.That(others).DoesNotContain(actual);
        await Assert.That(others.Distinct().Count()).IsEqualTo(others.Length);
    }

    /// <summary>
    /// The fingerprint of layout 1 is the digest of the canonical form that this test writes out. A stored
    /// fingerprint is never computed again, so that form must stay as it is.
    /// </summary>
    [Test]
    public async Task Fingerprint_OfLayoutOne_IsTheDigestOfTheCanonicalFormWrittenOut()
    {
        // Arrange
        const string Canonical = """{"type":"notes.add_note","version":1,"target":"epic://notes/main","preconditions":{},"input":{"lines":["a","b"],"text":"Remember"}}""";
        RequestEnvelope request = Envelope(input: """{"text":"Remember","lines":["a","b"]}""");

        // Act
        string actual = RequestFingerprint.Of(request);

        // Assert
        await Assert.That(actual).IsEqualTo("v1:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical))));
        await Assert.That(actual).IsEqualTo("v1:D88E54FC5E96779D1E0009CE769C1F729200D684B9AC108AE10A1E313FAF6C91");
    }

    /// <summary>
    /// The fingerprint of layout 1 has one fixed value for a request with escapes in its strings and its names, a
    /// whole surrogate pair, numbers in several spellings, a member given twice and every kind of value. The value
    /// was computed before text that is not valid Unicode was refused, and stored rows hold such values.
    /// </summary>
    [Test]
    public async Task Fingerprint_OfLayoutOne_KeepsItsValueForEveryKindOfContent()
    {
        // Arrange
        const string Input = """{"text":"Caf\u00E9 \uD83D\uDE00 \"<b>\" a\/b +1\n","\u00E9tiquette":null,"lines":["b","a"],"size":{"z":1.0,"a":1e3,"Z":-0},"done":true,"same":1,"same":2}""";

        // Act
        string actual = RequestFingerprint.Of(Envelope(input: Input, preconditions: """{"expectedRevision":"r\u0031"}"""));

        // Assert
        await Assert.That(actual).IsEqualTo("v1:A6F3803569E0EDFAC0EC6CEF5E70F4278AD60BAF3E6CB69E88ACB3FD3A589382");
    }

    /// <summary>
    /// A request with half of a surrogate pair in its preconditions or its input has no fingerprint, and the library
    /// names the member that holds it.
    /// </summary>
    /// <param name="inPreconditions">Whether the preconditions hold the half of a pair, and not the input.</param>
    /// <param name="member">The member that the library names.</param>
    [Test]
    [Arguments(false, "input")]
    [Arguments(true, "preconditions")]
    public async Task Fingerprint_OfTextThatIsNotValidUnicode_DoesNotExist(bool inPreconditions, string member)
    {
        // Arrange
        string text = $$"""{"expectedRevision":"{{Escape(0xD800)}}"}""";
        RequestEnvelope request = inPreconditions ? Envelope(preconditions: text) : Envelope(input: text);

        // Act
        bool exists = RequestFingerprint.TryOf(request, out string? fingerprint, out string? unreadable);
        Action act = () => RequestFingerprint.Of(request);

        // Assert
        await Assert.That((exists, fingerprint, unreadable)).IsEqualTo((false, null, member));
        await Assert.That(act).ThrowsExactly<JsonException>();
    }

    /// <summary>
    /// What a request made is kept as text and read back as it was, so a repeat gets the receipt of the first send.
    /// </summary>
    [Test]
    public async Task Made_IsReadBackAsItWasKept()
    {
        // Arrange
        var made = new RequestMade([new("created", "epic://notes/main/7"), new("revised", "epic://notes/main", "r1", "r2")], "1 note's worth added.");

        // Act
        string kept = made.ToJson();
        var read = RequestMade.Read(kept);
        Action broken = () => RequestMade.Read("""{"effects":[{"kind":"created"}],"difference":"x"}""");

        // Assert
        await Assert.That(kept).IsEqualTo(
            """{"effects":[{"kind":"created","address":"epic://notes/main/7"},{"kind":"revised","address":"epic://notes/main","previousRevision":"r1","revision":"r2"}],"difference":"1 note's worth added."}""");
        await Assert.That(read.Effects).IsEquivalentTo(made.Effects);
        await Assert.That(read.Difference).IsEqualTo(made.Difference);
        await Assert.That(broken).ThrowsExactly<JsonException>();
    }

    /// <summary>
    /// A request that names no offered type, no offered version or a target of the wrong kind is refused before
    /// anything is demanded of the caller, so it uses no permit and no budget, and its content is not read.
    /// </summary>
    /// <param name="type">The type that the request names.</param>
    /// <param name="version">The version that the request names.</param>
    /// <param name="target">The target that the request names.</param>
    /// <param name="code">The code of the refusal.</param>
    [Test]
    [Arguments("notes.remove_note", 1, Notebook, "unknown_type")]
    [Arguments("notes.add_note", 2, Notebook, "unsupported_version")]
    [Arguments("notes.add_note", 1, "epic://elsewhere/main", "invalid_target")]
    public async Task Request_ThatNamesNothingOffered_IsRefusedBeforeAnythingIsDemanded(string type, int version, string target, string code)
    {
        // Arrange
        var notes = new Notes();
        var caller = new Caller("notes.write");
        var records = new Records();
        RequestPipeline<Notes> sut = Pipeline(records);

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(type: type, version: version, target: target), new(RequestDoor.Http, "person-1"),
            caller, notes, CancellationToken.None);

        // Assert
        await Assert.That(receipt.Code!.Value.Name()).IsEqualTo(code);
        await Assert.That(receipt.Retry).IsEqualTo(RequestRetry.FixRequest);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(receipt.Failure!.Failure).IsEqualTo(ModuleFailure.Validation);
        await Assert.That(caller.Demanded).IsEmpty();
        await Assert.That(notes.Calls).IsEmpty();
        await Assert.That(records.Taken).IsEquivalentTo(new[]
        {
            new RequestRecord(type == "notes.add_note" ? type : RequestRecord.UnknownType, version, s_request, RequestOutcome.Rejected, receipt.Code,
                RequestDoor.Http, Confirmed: false, Fingerprint: null)
        });
    }

    /// <summary>
    /// A caller without the action is refused before the input is read: the refusal is the same for an input that
    /// breaks the contract, the handler does not run, and the permission was asked for the target and its context.
    /// </summary>
    [Test]
    public async Task Caller_WithoutTheAction_IsRefusedBeforeTheInputIsRead()
    {
        // Arrange
        var notes = new Notes();
        var caller = new Caller();
        var records = new Records();
        RequestPipeline<Notes> sut = Pipeline(records);

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(input: """{"notAField":1}"""), s_origin, caller, notes, CancellationToken.None);

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.NotAllowed);
        await Assert.That(receipt.Retry).IsEqualTo(RequestRetry.AfterPermission);
        await Assert.That(receipt.Message).IsEqualTo("Notes access is not authorized.");
        await Assert.That(receipt.Field).IsNull();
        await Assert.That(receipt.Failure!.Failure).IsEqualTo(ModuleFailure.Forbidden);
        await Assert.That(caller.Demanded).IsEquivalentTo(new[]
        {
            new CapabilityCheck("notes.write", Notebook, "notes.add_note", 1, InstallationKind.Standalone, RequestDoor.ModelTool)
        });
        await Assert.That(caller.Charged).IsEmpty();
        await Assert.That(notes.Calls).IsEmpty();
        await Assert.That(records.Taken.Single().Fingerprint).IsNull();
    }

    /// <summary>
    /// A target that a caller spells another way reaches the permission check, the fingerprint and the handler as
    /// the request type writes it. A rule on a target cannot be passed with another spelling, and a repeat in another
    /// spelling is the same request.
    /// </summary>
    [Test]
    public async Task Target_SpelledAnotherWay_IsCheckedHashedAndKeptAsItsTypeWritesIt()
    {
        // Arrange
        var notes = new Notes();
        var caller = new Caller("notes.write");
        var records = new Records();
        RequestPipeline<Notes> sut = Pipeline(records);

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(target: "epic://notes/MAIN"), s_origin, caller, notes, CancellationToken.None);

        // Assert
        string fingerprint = RequestFingerprint.Of(Envelope());
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Applied);
        await Assert.That(caller.Demanded.Select(check => check.Target)).IsEquivalentTo(new[] { Notebook });
        await Assert.That(notes.Entries.Select(entry => (entry.Target, entry.Fingerprint))).IsEquivalentTo(new[] { (Notebook, fingerprint) });
        await Assert.That(records.Taken.Single().Fingerprint).IsEqualTo(fingerprint);
    }

    /// <summary>
    /// A caller whose rate limit has no permit left is refused with <c>budget_spent</c> and the message of the limit.
    /// </summary>
    [Test]
    public async Task Caller_WhoseRateLimitIsSpent_IsRefusedAsThrottled()
    {
        // Arrange
        var caller = new Caller("notes.write") { PermitSpent = true };
        RequestPipeline<Notes> sut = Pipeline();

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(), s_origin, caller, new Notes(), CancellationToken.None);

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.BudgetSpent);
        await Assert.That(receipt.Retry).IsEqualTo(RequestRetry.Wait);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(receipt.Failure!.Failure).IsEqualTo(ModuleFailure.Throttled);
        await Assert.That(receipt.Message).IsEqualTo("The budget is spent.");
    }

    /// <summary>
    /// The budget of the effect is drawn by the operation of the handler and not by the permission step: a request
    /// that the contract refuses and an operation that does not draw cost nothing of it, an operation that draws
    /// twice pays once, and a budget that is spent refuses the request with <c>budget_spent</c>.
    /// </summary>
    [Test]
    public async Task EffectBudget_IsDrawnByTheOperationAndOnce()
    {
        // Arrange
        var caller = new Caller("notes.write");
        var spent = new Caller("notes.write") { EffectSpent = true };
        RequestPipeline<Notes> sut = Pipeline();

        // Act
        await sut.RunAsync(Envelope(input: """{"notAField":1}"""), s_origin, caller, new Notes { Draws = 2 }, CancellationToken.None);
        await sut.RunAsync(Envelope(), s_origin, caller, new Notes { Draws = 0 }, CancellationToken.None);
        int before = caller.Charged.Count;
        await sut.RunAsync(Envelope(), s_origin, caller, new Notes { Draws = 2 }, CancellationToken.None);
        RequestReceipt refused = await sut.RunAsync(Envelope(), s_origin, spent, new Notes { Draws = 1 }, CancellationToken.None);

        // Assert
        await Assert.That(before).IsEqualTo(0);
        await Assert.That(caller.Charged).IsEquivalentTo(new[]
        {
            new CapabilityCheck("notes.write", Notebook, "notes.add_note", 1, InstallationKind.Standalone, RequestDoor.ModelTool)
        });
        await Assert.That(caller.Demanded.Count).IsEqualTo(3);
        await Assert.That(refused.Code).IsEqualTo(RequestCode.BudgetSpent);
        await Assert.That(refused.Outcome).IsEqualTo(RequestOutcome.Rejected);
    }

    /// <summary>
    /// A request that breaks the contract is refused with the first field at fault and the address of the contract,
    /// and its message names every fault.
    /// </summary>
    /// <param name="preconditions">The preconditions of the request, as JSON, or null for none.</param>
    /// <param name="input">The input of the request, as JSON.</param>
    /// <param name="field">The field that the receipt names.</param>
    /// <param name="message">The message of the receipt.</param>
    [Test]
    [Arguments(null, """{}""", "input.text", "input.text is required.")]
    [Arguments(null, """{"text":7}""", "input.text", "input.text must be a string, but is a number.")]
    [Arguments(null, """{"text":"x","tag":null}""", "input.tag", "input.tag must be a string, but is null.")]
    [Arguments(null, """{"text":"x","body":"y"}""", "input.body", "input.body is not a field of this request type.")]
    [Arguments(null, """{"text":"x","lines":["a",2]}""", "input.lines[1]", "input.lines[1] must be a string, but is a number.")]
    [Arguments(null, "null", "input", "input must be an object, but is null.")]
    [Arguments("""{"other":"1"}""", """{"text":"x"}""", "preconditions.other", "preconditions.other is not a precondition of this request type.")]
    [Arguments("""{"expectedRevision":4}""", """{"text":"x"}""", "preconditions.expectedRevision", "preconditions.expectedRevision must be a string.")]
    [Arguments("[]", """{}""", "preconditions", "preconditions must be an object. input.text is required.")]
    [Arguments(null, """{"text":"x","text":"y"}""", "input.text", "input.text is given more than once. Give it once.")]
    [Arguments(null, """{"text":"x","text":"x","text":"z"}""", "input.text", "input.text is given more than once. Give it once.")]
    [Arguments(null, """{"text":"x","body":"y","body":"z"}""", "input.body", "input.body is not a field of this request type. input.body is given more than once. Give it once.")]
    [Arguments("""{"expectedRevision":"r1","expectedRevision":"r2"}""", """{"text":"x"}""", "preconditions.expectedRevision", "preconditions.expectedRevision is given more than once. Give it once.")]
    public async Task Request_ThatBreaksTheContract_IsRefusedWithTheFieldAndTheContractAddress(string? preconditions, string input, string field,
        string message)
    {
        // Arrange
        var notes = new Notes();
        var records = new Records();
        RequestPipeline<Notes> sut = Pipeline(records);

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(input: input, preconditions: preconditions), s_origin, new Caller("notes.write"),
            notes, CancellationToken.None);

        // Assert
        await Assert.That(receipt.Code).IsEqualTo(RequestCode.InvalidInput);
        await Assert.That(receipt.Retry).IsEqualTo(RequestRetry.FixRequest);
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Rejected);
        await Assert.That(receipt.Field).IsEqualTo(field);
        await Assert.That(receipt.Message).IsEqualTo(message);
        await Assert.That(receipt.Contract).IsEqualTo("epic://contracts/notes.add_note/1");
        await Assert.That(notes.Calls).IsEmpty();
        await Assert.That(records.Taken.Single().Fingerprint).IsNotNull();
    }

    /// <summary>
    /// A request with text that is not valid Unicode, which is half of a surrogate pair or bytes that are not UTF-8,
    /// has no canonical form and so no fingerprint. It is refused with <c>invalid_input</c> and the member that holds
    /// the text, the handler does not run, nothing of the budget of the effect is drawn, and the refusal is recorded
    /// like any other.
    /// </summary>
    /// <param name="place">Where the request holds the text.</param>
    /// <param name="field">The member of the request that the receipt names.</param>
    [Test]
    [Arguments("a string of the input", "input")]
    [Arguments("a string in a list of the input", "input")]
    [Arguments("the name of a member of the input", "input")]
    [Arguments("the second half alone", "input")]
    [Arguments("a precondition", "preconditions")]
    [Arguments("bytes in a string of the input", "input")]
    [Arguments("bytes in the name of a member of the input", "input")]
    [Arguments("bytes in a precondition", "preconditions")]
    public async Task Request_WithTextThatIsNotValidUnicode_IsRefusedWithoutAFingerprint(string place, string field)
    {
        // Arrange: JSON takes half of a pair as an escape, and the parser lets that and bytes that are not UTF-8 pass.
        string first = Escape(0xD800);
        RequestEnvelope envelope = place switch
        {
            "a string of the input" => Envelope(input: $$"""{"text":"{{first}}"}"""),
            "a string in a list of the input" => Envelope(input: $$"""{"text":"x","lines":["a","{{first}}"]}"""),
            "the name of a member of the input" => Envelope(input: $$"""{"text":"x","{{first}}":"y"}"""),
            "the second half alone" => Envelope(input: $$"""{"text":"{{Escape(0xDC00)}}"}"""),
            "a precondition" => Envelope(preconditions: $$"""{"expectedRevision":"{{first}}"}"""),
            "bytes in a string of the input" => Envelope() with { Input = NotUtf8("""{"text":"|"}""") },
            "bytes in the name of a member of the input" => Envelope() with { Input = NotUtf8("""{"text":"x","|":"y"}""") },
            "bytes in a precondition" => Envelope() with { Preconditions = NotUtf8("""{"expectedRevision":"|"}""") },
            _ => throw new ArgumentOutOfRangeException(nameof(place))
        };
        var notes = new Notes { Draws = 1 };
        var caller = new Caller("notes.write");
        var records = new Records();
        RequestPipeline<Notes> sut = Pipeline(records);

        // Act
        RequestReceipt receipt = await sut.RunAsync(envelope, s_origin, caller, notes, CancellationToken.None);

        // Assert
        await Assert.That(receipt.ToJson()).IsEqualTo(
            $$"""{"type":"notes.add_note","version":1,"requestId":"22222222-2222-4222-8222-222222222222","outcome":"rejected","code":"invalid_input","retry":"fix_request","message":"{{field}} holds text that is not valid Unicode, such as half of a surrogate pair.","field":"{{field}}","contract":"epic://contracts/notes.add_note/1","next":"Read the contract, correct the request and send it again."}""");
        await Assert.That(receipt.Failure!.Failure).IsEqualTo(ModuleFailure.Validation);
        await Assert.That(caller.Demanded.Count).IsEqualTo(1);
        await Assert.That(caller.Charged).IsEmpty();
        await Assert.That(notes.Calls).IsEmpty();
        await Assert.That(records.Taken).IsEquivalentTo(new[]
        {
            new RequestRecord("notes.add_note", 1, s_request, RequestOutcome.Rejected, RequestCode.InvalidInput, RequestDoor.ModelTool,
                Confirmed: false, Fingerprint: null)
        });
    }

    /// <summary>
    /// A whole surrogate pair is text like any other, whether a request writes it as two escapes or as the
    /// character itself: both are the same request, and it is applied.
    /// </summary>
    [Test]
    public async Task Request_WithAWholeSurrogatePair_IsAppliedWithOneFingerprintForBothSpellings()
    {
        // Arrange
        string escaped = $$"""{"text":"{{Escape(0xD83D)}}{{Escape(0xDE00)}}"}""";
        string written = $$"""{"text":"{{char.ConvertFromUtf32(0x1F600)}}"}""";
        var notes = new Notes();
        RequestPipeline<Notes> sut = Pipeline();

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(input: escaped), s_origin, new Caller("notes.write"), notes, CancellationToken.None);

        // Assert
        await Assert.That(receipt.Outcome).IsEqualTo(RequestOutcome.Applied);
        await Assert.That(notes.Entries.Single().Fingerprint).IsEqualTo(RequestFingerprint.Of(Envelope(input: written)));
    }

    /// <summary>
    /// A request that is applied answers with its effects, and a repeat that the store recognised answers
    /// <c>already_applied</c>. The handler gets what the store keeps of the request, the target, the input and the
    /// preconditions, and the record of the request carries the door and the fingerprint.
    /// </summary>
    /// <param name="repeated">Whether the store says that an earlier call applied the request.</param>
    /// <param name="outcome">The outcome that the receipt states.</param>
    [Test]
    [Arguments(false, "applied")]
    [Arguments(true, "already_applied")]
    public async Task Request_ThatIsApplied_AnswersWithItsEffects(bool repeated, string outcome)
    {
        // Arrange
        var notes = new Notes
        {
            Answer = new RequestResult.Applied([new("created", "epic://notes/main/7", Revision: "r2")], "1 note added.", repeated) { Next = "Nothing." }
        };
        var records = new Records();
        RequestPipeline<Notes> sut = Pipeline(records);
        RequestEnvelope envelope = Envelope(input: """{"text":"Remember","lines":["a"]}""", preconditions: """{"expectedRevision":"r1"}""");
        var origin = new RequestOrigin(RequestDoor.ViewTool, "person-1");

        // Act
        RequestReceipt receipt = await sut.RunAsync(envelope, origin, new Caller("notes.write"), notes, CancellationToken.None);

        // Assert
        string fingerprint = RequestFingerprint.Of(envelope);
        await Assert.That(receipt.Succeeded).IsTrue();
        await Assert.That(receipt.Failure).IsNull();
        await Assert.That(receipt.ToJson()).IsEqualTo(
            $$"""{"type":"notes.add_note","version":1,"requestId":"22222222-2222-4222-8222-222222222222","outcome":"{{outcome}}","effects":[{"kind":"created","address":"epic://notes/main/7","revision":"r2"}],"difference":"1 note added.","next":"Nothing."}""");
        await Assert.That(notes.Calls).IsEquivalentTo(new[] { "22222222-2222-4222-8222-222222222222 main Remember [a] expectedRevision=r1" });
        await Assert.That(notes.Entries).IsEquivalentTo(new[]
        {
            new RequestEntry(s_request, "notes.add_note", 1, fingerprint, Notebook, origin, Confirmed: false)
        });
        await Assert.That(records.Taken).IsEquivalentTo(new[]
        {
            new RequestRecord("notes.add_note", 1, s_request, repeated ? RequestOutcome.AlreadyApplied : RequestOutcome.Applied, null,
                RequestDoor.ViewTool, Confirmed: false, fingerprint)
        });
    }

    /// <summary>
    /// A stale precondition is refused by the handler with <c>head_changed</c> and the current revision, and the
    /// receipt says so as text, with its retry class.
    /// </summary>
    [Test]
    public async Task Request_WithAStalePrecondition_IsRefusedWithTheCurrentRevision()
    {
        // Arrange
        var notes = new Notes
        {
            Answer = new RequestResult.Refused(RequestCode.HeadChanged, "The notebook has a newer revision than the one this request names.")
            {
                Current = new Dictionary<string, string> { ["revision"] = "r9" },
                Next = "Read the notebook again and send a new request."
            }
        };
        RequestPipeline<Notes> sut = Pipeline();

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(preconditions: """{"expectedRevision":"r1"}"""), s_origin, new Caller("notes.write"),
            notes, CancellationToken.None);

        // Assert
        await Assert.That(receipt.Succeeded).IsFalse();
        await Assert.That(receipt.Failure).IsEqualTo(ToolFailure.Create(ModuleFailure.Conflict,
            "The notebook has a newer revision than the one this request names.", WriteOutcome.Rejected));
        await Assert.That(receipt.ToJson()).IsEqualTo(
            """{"type":"notes.add_note","version":1,"requestId":"22222222-2222-4222-8222-222222222222","outcome":"rejected","code":"head_changed","retry":"refresh","message":"The notebook has a newer revision than the one this request names.","current":{"revision":"r9"},"next":"Read the notebook again and send a new request."}""");
    }

    /// <summary>
    /// A failure that the classifier of the module knows becomes a refusal whose code follows from its kind. An
    /// unsettled commit states the outcome <c>unknown</c> and tells the caller to repeat the request.
    /// </summary>
    /// <param name="lost">Whether the failure is a commit whose acknowledgement was lost.</param>
    /// <param name="code">The code of the refusal.</param>
    /// <param name="retry">The retry class of the refusal.</param>
    /// <param name="outcome">The outcome of the refusal.</param>
    [Test]
    [Arguments(false, "storage_unavailable", "wait", "rejected")]
    [Arguments(true, "outcome_unknown", "same_request", "unknown")]
    public async Task Failure_ThatTheModuleClassifies_BecomesARefusalWithTheCodeOfItsKind(bool lost, string code, string retry, string outcome)
    {
        // Arrange
        var failure = new NotesFailure(lost);
        var notes = new Notes { Failure = failure };
        var records = new Records();
        RequestPipeline<Notes> sut = Pipeline(records);

        // Act
        RequestReceipt receipt = await sut.RunAsync(Envelope(), s_origin, new Caller("notes.write"), notes, CancellationToken.None);

        // Assert
        await Assert.That(receipt.Code!.Value.Name()).IsEqualTo(code);
        await Assert.That(receipt.Retry!.Value.Name()).IsEqualTo(retry);
        await Assert.That(receipt.Outcome.Name()).IsEqualTo(outcome);
        await Assert.That(receipt.Cause).IsSameReferenceAs(failure);
        await Assert.That(receipt.Next is not null).IsEqualTo(lost);
        await Assert.That(receipt.ToJson()).DoesNotContain("secret detail");
        await Assert.That(records.Taken.Single().Outcome.Name()).IsEqualTo(outcome);
    }

    /// <summary>
    /// A failure that the classifier does not know leaves the pipeline as the exception it is, and leaves no record.
    /// </summary>
    [Test]
    public async Task Failure_ThatTheModuleDoesNotClassify_LeavesThePipelineAsItIs()
    {
        // Arrange
        var notes = new Notes { Failure = new InvalidOperationException("A programming error.") };
        var records = new Records();
        RequestPipeline<Notes> sut = Pipeline(records);

        // Act
        Func<Task> act = async () => await sut.RunAsync(Envelope(), s_origin, new Caller("notes.write"), notes, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(records.Taken).IsEmpty();
    }

    private static RequestRegistry<Notes> Registry() => new("notes", InstallationKind.Standalone, [new(new AddNote(), Text())]);

    // Version 1 is retired, version 2 is deprecated and version 3 is supported.
    private static RequestRegistry<Notes> Versions() => new("notes", InstallationKind.Standalone,
    [
        new(new AddNote(2), Text()) { Deprecated = true },
        new(new AddNote(3), Text())
    ], [new("notes.add_note", 1)]);

    private static RequestPipeline<Notes> Pipeline(Records? records = null, RequestRegistry<Notes>? registry = null) => new(registry ?? Registry(),
        new ModuleInvocation("Notes access is not authorized.", static error => error is NotesFailure failure
            ? new(failure.Lost ? ModuleFailure.OutcomeUnknown : ModuleFailure.Unavailable, "The notes could not be stored.", error)
            : null),
        records ?? new Records());

    private static RequestText Text() => new("add a note", "Adds a note.", "Adds a note to a notebook.", "Address of the notebook.",
        new(new("11111111-1111-4111-8111-111111111111"), Notebook, new AddNoteInput("Buy milk's worth of tests.")))
    {
        Fields = new Dictionary<string, string> { ["text"] = "The note." },
        Preconditions = new Dictionary<string, string> { ["expectedRevision"] = "Optional. The revision the notebook must have." }
    };

    private static RequestEnvelope Envelope(string type = "notes.add_note", int version = 1, string target = Notebook,
        string input = """{"text":"Remember"}""", string? preconditions = null) =>
        new(type, version, s_request, target, preconditions is null ? null : JsonElement.Parse(preconditions), JsonElement.Parse(input));

    // One UTF-16 code unit as JSON writes it inside a string: a backslash, the letter u and four hexadecimal digits.
    private static string Escape(int codeUnit) => $"\\u{codeUnit:X4}";

    // A JSON text as bytes, with a byte that UTF-8 never holds in the place of each vertical bar.
    private static JsonElement NotUtf8(string json) =>
        JsonElement.Parse([.. Encoding.UTF8.GetBytes(json).Select(part => part == (byte)'|' ? (byte)0xFF : part)]);

    private sealed record AddNoteInput(string Text, string? Tag = null, IReadOnlyList<string>? Lines = null);

    private sealed record NotebookTarget(string Name);

    // The application operations of the test module: they keep what a handler was called with and answer as told.
    private sealed class Notes
    {
        internal List<string> Calls { get; } = [];

        internal List<RequestEntry> Entries { get; } = [];

        internal RequestResult Answer { get; init; } = new RequestResult.Applied([new("created", "epic://notes/main/1")], "1 note added.");

        internal Exception? Failure { get; init; }

        // How often the operation draws the budget of the effect, as a store does inside its write.
        internal int Draws { get; init; }
    }

    private sealed class AddNote(int version = 1) : RequestType<Notes, NotebookTarget, AddNoteInput>("notes.add_note", version, "notebook")
    {
        internal IReadOnlyList<string> Actions { get; init; } = ["notes.write"];

        internal InstallationKind? OfferedIn { get; init; }

        internal RequestCompletion CompletesAs { get; init; } = RequestCompletion.InOneCommit;

        public override RequestCompletion Completion => CompletesAs;

        public override IReadOnlyList<RequestPrecondition> Preconditions => [new("expectedRevision", Required: false)];

        public override IReadOnlyList<string>? ActionsIn(InstallationKind kind) => OfferedIn is null || OfferedIn == kind ? Actions : null;

        // A notebook is named without regard to case, so one notebook has more than one spelling.
        protected override NotebookTarget? ReadTarget(string address) =>
            address.StartsWith("epic://notes/", StringComparison.Ordinal) ? new(address["epic://notes/".Length..].ToLowerInvariant()) : null;

        protected override string AddressOf(NotebookTarget target) => "epic://notes/" + target.Name;

        protected override ValueTask<RequestResult> RunAsync(Notes services, RequestCall<NotebookTarget, AddNoteInput> request,
            CancellationToken cancellationToken)
        {
            if (services.Failure is { } failure)
            {
                throw failure;
            }

            for (var draw = 0; draw < services.Draws; draw++)
            {
                request.Budget.Draw();
            }

            services.Entries.Add(request.Entry);
            services.Calls.Add($"{request.RequestId} {request.Target.Name} {request.Input.Text} [{string.Join(",", request.Input.Lines ?? [])}] " +
                string.Join(",", request.Preconditions.Select(precondition => $"{precondition.Key}={precondition.Value}")));
            return ValueTask.FromResult(services.Answer);
        }
    }

    private sealed class NotesFailure(bool lost) : Exception("The store failed with a secret detail.")
    {
        internal bool Lost { get; } = lost;
    }

    private sealed class Caller(params string[] allowed) : ICapabilityAuthorization
    {
        internal List<CapabilityCheck> Demanded { get; } = [];

        internal List<CapabilityCheck> Charged { get; } = [];

        internal bool PermitSpent { get; init; }

        internal bool EffectSpent { get; init; }

        public bool Allows(string action) => allowed.Contains(action);

        public void Demand(string action) => throw new InvalidOperationException("A typed request demands a check with its target and how it came in.");

        public void Demand(CapabilityCheck check)
        {
            Demanded.Add(check);
            if (!Allows(check.Action))
            {
                throw new CapabilityDeniedException(check.Action);
            }

            if (PermitSpent)
            {
                throw new Spent();
            }
        }

        public void Charge(CapabilityCheck check)
        {
            if (EffectSpent)
            {
                throw new Spent();
            }

            Charged.Add(check);
        }

        private sealed class Spent() : Exception("The budget is spent."), IBudgetRefusal;
    }

    private sealed class Records : IRequestRecorder
    {
        internal List<RequestRecord> Taken { get; } = [];

        public void Record(RequestRecord record) => Taken.Add(record);
    }
}
