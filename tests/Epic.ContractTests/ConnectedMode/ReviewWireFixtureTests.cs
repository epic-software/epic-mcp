using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Modules.Reviews.Live;
using Epic.Reviews.Live;
using Epic.Testing;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Holds the client records of connected Reviews to one finding update that a PC signed, under
/// <c>tests/Contracts/reviews-api</c>. The host checks its own records against a copy of the same file, so a change to
/// a wire record on one side alone fails a test on that side.
/// </summary>
/// <remarks>
/// <para>The fixture holds the exact text the PC signed, its signature, the public half of a key that was discarded
/// after signing, the flags of the scan and the hash of the shared finding.</para>
/// <para>Its identifiers are made up for tests. The owner and the workspace are the person and the seed workspace of
/// the host's test settings; the scan and the finding are mostly zeros. Only the two flags look random, because the PC
/// derives them from the scan ID. The scan of the host repository for private values reports every text with the shape
/// of an identifier, a made-up one too, so the fixture writes the first hyphen of each identifier as
/// <c>\u002D</c>, which JSON reads as a hyphen.</para>
/// </remarks>
[Property("Boundary", "Contract")]
public sealed class ReviewWireFixtureTests
{
    private static readonly string s_fixture = Path.Combine(RepositoryPaths.Root, "tests", "Contracts", "reviews-api", "signed-update.json");

    /// <summary>
    /// The identifiers of the fixture are the made-up values that the host's tests use as well, so neither copy holds
    /// an identifier that could belong to a real person, workspace or scan.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task Identifiers_OfTheFixture_AreMadeUpTestValues(CancellationToken cancellationToken)
    {
        // Arrange
        JsonNode fixture = await FixtureAsync(cancellationToken);

        // Act
        SharedReview finding = Update(fixture).Finding;

        // Assert
        await Assert.That(finding.Owner).IsEqualTo("0b1d0000-0000-4000-8000-000000000001");
        await Assert.That(finding.WorkspaceId).IsEqualTo(new Guid("5eed0001-0000-0000-0000-000000000001"));
        await Assert.That(finding.ScanId).IsEqualTo(new Guid("5ca00000-0000-4000-8000-000000000001"));
        await Assert.That(finding.FindingId).IsEqualTo(new Guid("f1d00000-0000-4000-8000-000000000001"));
        await Assert.That(new Guid(Text(fixture, "scanId"))).IsEqualTo(finding.ScanId);
    }

    /// <summary>
    /// The client signs its own serialization of a finding update, and the host verifies the signature over its
    /// serialization of the same values, so both must write the same text, escaped text included.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task Records_ReadFromTheSignedTexts_SerializeToTheSameText(CancellationToken cancellationToken)
    {
        // Arrange
        JsonNode fixture = await FixtureAsync(cancellationToken);

        // Act
        FindingUpdate update = Update(fixture);
        SharedReview finding = Finding(fixture);

        // Assert
        await Assert.That(update.Finding.Title).IsEqualTo("Cancelling a dispatched order refunds \u20AC12.50 to \u201CM\u00FCller & S\u00F8n\u201D");
        await Assert.That(Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(update, JsonSerializerOptions.Web)))
            .IsEqualTo(Text(fixture, "update"));
        await Assert.That(Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(finding, JsonSerializerOptions.Web)))
            .IsEqualTo(Text(fixture, "finding"));
        await Assert.That(update.Finding).IsEqualTo(finding);
    }

    /// <summary>
    /// The signature in the fixture holds for the bytes the client serializes, in the form the host verifies: IEEE
    /// P1363 over SHA-256 with a P-256 key given as a SubjectPublicKeyInfo.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task Signature_OfTheFixture_HoldsForTheBytesOfTheClient(CancellationToken cancellationToken)
    {
        // Arrange
        JsonNode fixture = await FixtureAsync(cancellationToken);
        FindingUpdate update = Update(fixture);
        byte[] signature = Convert.FromBase64String(Text(fixture, "signature"));
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(Text(fixture, "publicKey")), out _);

        // Act
        bool signed = key.VerifyData(JsonSerializer.SerializeToUtf8Bytes(update, JsonSerializerOptions.Web), signature,
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        bool changed = key.VerifyData(JsonSerializer.SerializeToUtf8Bytes(update with { Version = 2 }, JsonSerializerOptions.Web),
            signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        // Assert
        await Assert.That(key.KeySize).IsEqualTo(256);
        await Assert.That(signature.Length).IsEqualTo(64);
        await Assert.That(signed).IsTrue();
        await Assert.That(changed).IsFalse();
    }

    /// <summary>
    /// The device of the PC signs a finding update in the form the host verifies: IEEE P1363 over SHA-256 of the web
    /// JSON of the update. A device that signed in another form, such as DER, fails here before a host refuses it.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task Approve_OfTheDevice_SignsTheUpdateInTheFormTheHostVerifies(CancellationToken cancellationToken)
    {
        // Arrange
        JsonNode fixture = await FixtureAsync(cancellationToken);
        FindingUpdate expected = Update(fixture);
        using var device = new ReviewDevice(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        ReviewScan queued = Scan(fixture, expected.Finding);
        ReviewScan scan = queued with { Manifest = queued.Manifest with { PublicKey = device.PublicKey } };
        FlagReview track = Track(expected);
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(device.PublicKey), out _);

        // Act
        SignedUpdate approved = device.Approve(scan, track, track.ApprovalDigest);
        byte[] signature = Convert.FromBase64String(approved.Signature);
        bool signed = key.VerifyData(JsonSerializer.SerializeToUtf8Bytes(approved.Update, JsonSerializerOptions.Web), signature,
            HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        // Assert
        await Assert.That(approved.Update).IsEqualTo(expected with { CheckHash = approved.Update.CheckHash });
        await Assert.That(signature.Length).IsEqualTo(64);
        await Assert.That(signed).IsTrue();
    }

    /// <summary>
    /// The client derives the flags of the fixture for the assignments of its scan, and the signed update belongs to
    /// the second assignment.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task FlagIds_OfTheFixtureScan_AreTheFlagsOfTheClient(CancellationToken cancellationToken)
    {
        // Arrange
        JsonNode fixture = await FixtureAsync(cancellationToken);
        FindingUpdate update = Update(fixture);
        ReviewScan scan = Scan(fixture, update.Finding);
        Guid[] expected = [.. fixture["flagIds"]!.AsArray().Select(static flag => new Guid(flag!.GetValue<string>()))];

        // Act
        Guid[] flags = [.. Enumerable.Range(0, scan.Manifest.Agents).Select(scan.FlagId)];

        // Assert
        await Assert.That(scan.Manifest.Agents).IsEqualTo(2);
        await Assert.That(flags).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(update.FlagId).IsEqualTo(flags[1]);
    }

    /// <summary>
    /// The projection hash the client sends when a scan completes is the hash in the fixture, and the client hashes a
    /// finding update over the same text it signs.
    /// </summary>
    /// <param name="cancellationToken">Ends the test at its time limit.</param>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task ProjectionHash_OfTheSharedFinding_IsTheHashOfTheFixture(CancellationToken cancellationToken)
    {
        // Arrange
        JsonNode fixture = await FixtureAsync(cancellationToken);
        FindingUpdate update = Update(fixture);

        // Act
        string projection = ReviewScan.Hash(Finding(fixture));
        string ofTheOriginal = ReviewScan.Hash(update.Finding);
        string ofTheUpdate = ReviewScan.Hash(update);

        // Assert
        await Assert.That(projection).IsEqualTo(Text(fixture, "projectionHash"));
        await Assert.That(ofTheOriginal).IsEqualTo(projection);
        await Assert.That(ofTheUpdate).IsEqualTo(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text(fixture, "update")))));
    }

    private static async Task<JsonNode> FixtureAsync(CancellationToken cancellationToken) =>
        JsonNode.Parse(await File.ReadAllTextAsync(s_fixture, cancellationToken))!;

    private static string Text(JsonNode fixture, string name) => fixture[name]!.GetValue<string>();

    private static FindingUpdate Update(JsonNode fixture) =>
        JsonSerializer.Deserialize<FindingUpdate>(Text(fixture, "update"), JsonSerializerOptions.Web)!;

    private static SharedReview Finding(JsonNode fixture) =>
        JsonSerializer.Deserialize<SharedReview>(Text(fixture, "finding"), JsonSerializerOptions.Web)!;

    // The scan the PC queued: its frozen values are those of the finding it shared.
    private static ReviewScan Scan(JsonNode fixture, SharedReview finding)
    {
        var manifest = new ScanManifest(new Guid(Text(fixture, "scanId")), null, finding.Repository, finding.Branch, finding.Head,
            finding.Digest, finding.Investigator, fixture["agents"]!.GetValue<int>(), Text(fixture, "publicKey"));
        return new(Guid.NewGuid(), Guid.NewGuid(), new(finding.WorkspaceId, finding.Owner), manifest,
            new("Can a dispatched order be cancelled?", ["Trace the cancellation"], ["src/Orders/Rules.cs"], []),
            finding.VerifiedAt, new(4, "Completed", manifest.Agents), new Observation?[manifest.Agents]);
    }

    // The flag of the update after one confirmed check of the original commit, so that the update of the fixture is the
    // next version it shares. Only the check hash differs: the PC takes it from the proof it holds.
    private static FlagReview Track(FindingUpdate update)
    {
        var request = new ReviewRequest(Guid.NewGuid(), update.Revision, false, update.CheckedAt, update.Finding.Owner, update.Model,
            update.Branch, update.Head, "tree", "input");
        var result = new Observation("verification", update.Model, update.CheckedAt, update.CheckedAt, update.Verdict,
            update.Finding.Title, update.Finding.Impact, "src/Orders/Rules.cs", 42, "Dispatch has no guard.",
            "Pending orders can still be cancelled.");
        var proof = new VerificationRun(update.FlagId, update.Branch, update.Head, "tree", "input", result)
        {
            Measured = new("Cancel(dispatched)", "refunded", "Cancel(pending)", "refunded")
        };
        return new(update.FlagId, 1, update.Revision, update.State, [new(request, update.Verdict, update.CheckedAt, update.State, Proof: proof)],
            Finding: update.Finding);
    }
}
