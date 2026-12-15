using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Epic.Index;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host that repeats the credential it was sent in a good answer, that no operation uses
/// such an answer: a read fails and a write has an unknown outcome. A text that only looks like it, another token of the
/// same server, is still given.
/// </summary>
public sealed class RemoteIndexRepeatedTokenTests
{
    private const string Markdown = "text/markdown; charset=utf-8";

    private static readonly string s_token = Token("ada");
    private static readonly string s_renewed = Token("ada, after a renewal");
    private static readonly string s_sample = Token("a person in an example");
    private static readonly Dictionary<string, string> s_tag = new() { ["ETag"] = "\"v1\"" };

    [Test]
    [EpicRequirement("REQ-C08")]
    [MethodDataSource(nameof(Operations))]
    public async Task Operation_GoodAnswerThatHoldsTheToken_IsNotUsed(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.HostOf(operation)
            .Answer(200, DossierWire.Answer(operation, $"See {s_token}."), DossierWire.MediaType(operation));
        await using var index = new ConnectedIndex(host, new FixedHostTokens(s_token));

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That((failure.GetType(), failure.InnerException?.Message)).IsEqualTo(
            (FailureOf(operation), "The answer of the host repeated the access token and was left out."));
        await Assert.That(failure.ToString()).DoesNotContain(s_token);
    }

    /// <summary>
    /// JSON can write every character of a text as an escape. The text that a caller would get is what counts.
    /// </summary>
    /// <param name="operation">The name of an operation whose answer is JSON.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [MethodDataSource(nameof(OperationsWithAJsonAnswer))]
    public async Task Operation_GoodAnswerThatHoldsTheTokenInEscapes_IsNotUsed(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        string escaped = string.Concat(s_token.Select(static character => $"\\u{(int)character:x4}"));
        ScriptedHost host = DossierWire.HostOf(operation)
            .Answer(200, DossierWire.Answer(operation, s_token).Replace(s_token, escaped, StringComparison.Ordinal));
        await using var index = new ConnectedIndex(host, new FixedHostTokens(s_token));

        // Act
        Func<Task> act = () => DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        Exception failure = (await Assert.That(act).ThrowsException())!;
        await Assert.That(failure.GetType()).IsEqualTo(FailureOf(operation));
    }

    /// <summary>
    /// A document that explains the sign-in of a server shows one of its tokens. The token of the reader has the same
    /// header, and claims that start with the same audience and the same issuer. The signature is another one.
    /// </summary>
    /// <param name="operation">The name of the operation.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C01")]
    [MethodDataSource(nameof(Operations))]
    public async Task Operation_GoodAnswerWithAnotherTokenOfTheSameServer_IsUsed(string operation, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.HostOf(operation)
            .Answer(200, DossierWire.Answer(operation, $"See {s_sample}."), DossierWire.MediaType(operation));
        await using var index = new ConnectedIndex(host, new FixedHostTokens(s_token));

        // Act
        await DossierWire.CallAsync(index, operation, cancellationToken);

        // Assert
        await Assert.That(host.Requests.Count).IsEqualTo(IndexContractOperations.FirstSlice.Contains(operation) ? 1 : 2);
    }

    /// <summary>
    /// A host can cut a token short. A run of 32 characters of the signature is the token, wherever it stands in the
    /// text, and a shorter one is not.
    /// </summary>
    /// <param name="length">The number of characters of the signature that the text holds.</param>
    /// <param name="refused">Whether the text must be refused.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(32, true)]
    [Arguments(31, false)]
    public async Task ReadMarkdownAsync_PartOfTheSignature_CountsFromThirtyTwoCharactersOn(int length, bool refused,
        CancellationToken cancellationToken)
    {
        // Arrange
        string part = s_token.Substring(s_token.LastIndexOf('.') + 6, length);
        string[] texts = [.. Enumerable.Range(0, 33).Select(place => $"{new string('#', place)} {part} and so on")];
        var host = new ScriptedHost();
        foreach (string text in texts)
        {
            host.Answer(200, text, Markdown);
        }

        await using var index = new ConnectedIndex(host, new FixedHostTokens(s_token));

        // Act
        List<string?> read = [];
        while (read.Count < texts.Length)
        {
            read.Add(await ReadOrNullAsync(index, cancellationToken));
        }

        // Assert
        await Assert.That(read).IsEquivalentTo(texts.Select(text => refused ? null : text), CollectionOrdering.Matching);
    }

    /// <summary>
    /// What stands before the signature opens nothing without it, and it is what the tokens of a server share. A token
    /// of another form has no signature that could be told apart: one without a dot counts as a whole, and one with more
    /// dots, which is encrypted, behind its header.
    /// </summary>
    /// <param name="form">The form of the token and the part of it that the text holds.</param>
    /// <param name="refused">Whether the text must be refused.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("signed, without its signature", false)]
    [Arguments("without a dot, its start", true)]
    [Arguments("without a dot, its end", true)]
    [Arguments("encrypted, its header", false)]
    [Arguments("encrypted, behind its header", true)]
    public async Task ReadMarkdownAsync_PartOfATokenOfAnotherForm_CountsWhereNoOtherTokenHasIt(string form, bool refused,
        CancellationToken cancellationToken)
    {
        // Arrange
        string header = Part("""{"alg":"dir","enc":"A256GCM","iss":"https://login.test/tenant-one"}""");
        string opaque = Signature("opaque") + Signature("opaque too");
        string encrypted = $"{header}..{Signature("iv")[..16]}.{Signature("text")}.{Signature("tag")[..22]}";
        (string token, string part) = form switch
        {
            "signed, without its signature" => (s_token, s_token[..s_token.LastIndexOf('.')]),
            "without a dot, its start" => (opaque, opaque[..40]),
            "without a dot, its end" => (opaque, opaque[^40..]),
            "encrypted, its header" => (encrypted, header),
            _ => (encrypted, encrypted[^60..])
        };
        ScriptedHost host = new ScriptedHost().Answer(200, $"See {part} for an example.", Markdown);
        await using var index = new ConnectedIndex(host, new FixedHostTokens(token));

        // Act
        string? read = await ReadOrNullAsync(index, cancellationToken);

        // Assert
        await Assert.That(read is null).IsEqualTo(refused);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReadMarkdownAsync_GoodAnswerAfterARenewalThatHoldsEitherToken_IsNotUsed(bool renewed, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(401).Answer(200, $"See {(renewed ? s_renewed : s_token)}.", Markdown);
        await using var index = new ConnectedIndex(host, new FixedHostTokens(s_token, s_renewed));

        // Act
        string? read = await ReadOrNullAsync(index, cancellationToken);

        // Assert
        await Assert.That(read).IsNull();
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ReadMarkdownAsync_TextThatHoldsTheTokenAndHasATag_IsNotKept(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, s_tag, $"See {s_token}.", Markdown).Answer(200, s_tag, "# One", Markdown);
        await using var index = new ConnectedIndex(host, new FixedHostTokens(s_token));

        // Act
        string? first = await ReadOrNullAsync(index, cancellationToken);
        string? second = await ReadOrNullAsync(index, cancellationToken);

        // Assert
        await Assert.That((first, second, host.Headers[1].ContainsKey("If-None-Match"))).IsEqualTo(((string?)null, (string?)"# One", false));
    }

    /// <summary>
    /// The text was kept while the token in it was not in use yet. The call that finds it unchanged was sent with it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task ReadMarkdownAsync_KeptTextThatHoldsTheTokenOfARenewal_IsNotGivenOut(CancellationToken cancellationToken)
    {
        // Arrange
        string text = $"See {s_renewed}.";
        ScriptedHost host = new ScriptedHost().Answer(200, s_tag, text, Markdown).Answer(401).Answer(304, s_tag);
        await using var index = new ConnectedIndex(host, new FixedHostTokens(s_token, s_renewed));

        // Act
        string? first = await ReadOrNullAsync(index, cancellationToken);
        string? second = await ReadOrNullAsync(index, cancellationToken);

        // Assert
        await Assert.That((first, second, host.Requests.Count)).IsEqualTo(((string?)text, (string?)null, 3));
    }

    /// <summary>
    /// Half of a surrogate pair is no text. In a member that local Epic does not know it reaches nobody, so the answer
    /// is still used.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task CatalogAsync_MemberLocalEpicDoesNotKnowThatIsNoText_IsIgnored(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = new ScriptedHost().Answer(200, """{"workspaces":[],"indexes":[],"addedLater":"\ud800"}""");
        await using var index = new ConnectedIndex(host);

        // Act
        IndexCatalog catalog = await index.Catalogs.CatalogAsync(cancellationToken);

        // Assert
        await Assert.That(catalog.Indexes).IsEmpty();
    }

    /// <summary>
    /// Gets the names of every operation of the Index API on Index data. A view ticket that repeats the token has a
    /// test of its own in <c>RemoteIndexViewTicketTests</c>.
    /// </summary>
    /// <returns>The names, as a host states them.</returns>
    public static IEnumerable<string> Operations() => IndexContractOperations.All.Except([IndexContractOperations.IssueViewTicket]);

    /// <summary>
    /// Gets the names of the operations whose answer is a record and not a text or bytes.
    /// </summary>
    /// <returns>The names, as a host states them.</returns>
    public static IEnumerable<string> OperationsWithAJsonAnswer() =>
        Operations().Where(static operation => DossierWire.MediaType(operation).StartsWith("application/json", StringComparison.Ordinal));

    private static Type FailureOf(string operation) => operation is IndexContractOperations.CreateIndex or IndexContractOperations.CreateFolder
        or IndexContractOperations.Upload || DossierWire.Writes().Contains(operation)
        ? typeof(IndexCommitUnknownException)
        : typeof(IndexStorageException);

    private static async Task<string?> ReadOrNullAsync(ConnectedIndex index, CancellationToken cancellationToken)
    {
        try
        {
            return await index.Documents.ReadMarkdownAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Document, cancellationToken);
        }
        catch (IndexStorageException)
        {
            return null;
        }
    }

    // A signed token of one server for one person, in three parts as a JWT has them. The header and the start of the
    // claims are the same in every token of that server, and the signature is in no other one.
    private static string Token(string person)
    {
        string header = Part("""{"alg":"RS256","typ":"at+jwt","kid":"the-one-key-of-the-server"}""");
        string claims = Part($$"""{"aud":"api://the-one-host","iss":"https://login.test/tenant-one","sub":"{{person}}"}""");
        return $"{header}.{claims}.{Signature(person)}";
    }

    // 43 characters that only this text gives.
    private static string Signature(string signed) => Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(signed)));

    private static string Part(string json) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(json));
}
