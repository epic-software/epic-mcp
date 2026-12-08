using Epic.Primitives;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Code;
using Epic.Reviews.Domain.Flag;
using Epic.Reviews.Domain.Verification;

namespace Epic.Domain.Tests;

/// <summary>
/// Pins the value, copy and provenance rules of authored Reviews evidence without external dependencies.
/// </summary>
[Property("Requirement", "evidence-contracts")]
public sealed class EvidenceTests
{
    private static Func<string, Severity> Sut => value => new Severity(value);

    /// <summary>
    /// Preserves value equality after copying evidence and rejects entries without a value.
    /// </summary>
    [Test]
    public async Task EvidenceList_CopiesSourceAndUsesSequenceEquality()
    {
        // Arrange
        Citation[] original = new[] { new Citation("first"), new Citation("second") };
        var snapshot = new EvidenceList<Citation>(original);

        // Act
        original[0] = new("changed");

        // Assert
        await Assert.That(snapshot[0].Reference).IsEqualTo("first");
        await Assert.That(snapshot.Count).IsEqualTo(2);
        var same = new EvidenceList<Citation>([new("first"), new("second")]);
        await Assert.That(same.Equals(snapshot)).IsTrue();
        await Assert.That(same.GetHashCode()).IsEqualTo(snapshot.GetHashCode());
        await Assert.That(new EvidenceList<Citation>([new("second"), new("first")])).IsNotEqualTo(snapshot);
        await Assert.That(() => new EvidenceList<Citation>(null!)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => new EvidenceList<Citation>([null!])).ThrowsExactly<InputRuleException>();
    }

    /// <summary>
    /// Keeps authored opaque values verbatim and rejects values that lack required text.
    /// </summary>
    [Test]
    public async Task OpaqueValues_PreserveExactTextWithoutInventingFormatsOrVocabulary()
    {
        // Arrange

        // Act
        var actual = new LineRange("author-defined range").Value;

        // Assert
        await Assert.That(actual).IsEqualTo("author-defined range");
        await Assert.That(new VerificationOutcome("needs another observation").Value).IsEqualTo("needs another observation");
        await Assert.That(new FindingId("same").Value).IsEqualTo("same");
        await Assert.That<object>(new FlagId("same")).IsNotEqualTo((object)new FindingId("same"));
        await Assert.That(new FindingId("same")).IsEqualTo(new FindingId("same"));
        await Assert.That(new FindingId("same")).IsNotEqualTo(new FindingId("Same"));
        await Assert.That(() => new FindingId(" ")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new RepositoryKey(null!)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new Severity("")).ThrowsExactly<InputRuleException>();
    }

    [Test]
    [Arguments("Critical", "Critical")]
    [Arguments("high", "High")]
    [Arguments("Medium", "Medium")]
    [Arguments("Low", "Low")]
    public async Task Severity_UsesTheCanonicalReviewScale(string input, string expected)
    {
        // Arrange

        // Act
        var actual = Sut(input).Value;

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// Rejects new severity labels outside the supported scale.
    /// </summary>
    [Test]
    [Arguments("major")]
    [Arguments("1")]
    public async Task Severity_RejectsUnknownLabels(string input)
    {
        // Arrange

        // Act
        Func<Severity> act = () => Sut(input);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
    }

    [Test]
    [Arguments(ExecutionOutcome.Reproduced)]
    [Arguments(ExecutionOutcome.NotReproduced)]
    [Arguments(ExecutionOutcome.Inconclusive)]
    [Arguments(ExecutionOutcome.Blocked)]
    [Arguments(ExecutionOutcome.NotRun)]
    public async Task ExecutionRun_RetainsEachSourceOutcomeAndSeparateAttribution(ExecutionOutcome outcome)
    {
        // Arrange

        // Act
        var run = new ExecutionRun(outcome, "execution supplier", "");

        // Assert
        await Assert.That(run.Outcome).IsEqualTo(outcome);
        await Assert.That(run.SuppliedBy).IsEqualTo("execution supplier");
        await Assert.That(run.Output).IsEqualTo("");
        await Assert.That(new ExecutionRun(outcome).Output).IsNull();
        await Assert.That(() => new ExecutionRun((ExecutionOutcome)999)).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task ReproductionPlan_DoesNotFabricateExecutionOrVerification()
    {
        // Arrange
        var plan = new ReproductionReport("Run the described check");

        // Act
        var initialized = new ReproductionReport("Run the described check", new([]), new([]));

        // Assert
        await Assert.That(plan.ExecutionRuns).IsNull();
        await Assert.That(plan.Verification).IsNull();
        await Assert.That(initialized.ExecutionRuns!).IsEmpty();
        await Assert.That(initialized.Verification!).IsEmpty();
        await Assert.That(initialized).IsNotEqualTo(plan);
    }

    /// <summary>
    /// Allows a repository and commit alone and rejects conflicting supplied placements.
    /// </summary>
    [Test]
    public async Task SourcePin_AllowsRepositoryAndCommitWithoutInventingPlacement()
    {
        // Arrange
        var repository = new RepositoryKey("repository-a");

        // Act
        var pin = new SourcePin(repository, "opaque-commit");

        // Assert
        await Assert.That(pin.CodeReference).IsNull();
        var placement = new CodeReference(repository, "opaque-commit", "src/code.cs", new("authored range"));
        await Assert.That(new SourcePin(repository, "opaque-commit", placement).CodeReference).IsSameReferenceAs(placement);
        await Assert.That(() => new SourcePin(new("other"), "opaque-commit", placement)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new SourcePin(repository, "other-commit", placement)).ThrowsExactly<InputRuleException>();
    }

    [Test]
    public async Task VerificationObservation_PreservesSuppliedFactsAndDoesNotInferAuthority()
    {
        // Arrange
        ConcernContentRevision revision = Samples.Revision();
        var pin = new SourcePin(new("examined-repository"), "examined-commit");
        var observation = new VerificationObservation(new("observation-a"), revision.Reference, pin, new("Authored conclusion"),
            Samples.At, Samples.At.AddDays(-1), "verification supplier", "preconditions", "limited scope");

        // Act
        var later = new VerificationObservation(new("observation-b"), revision.Reference, pin, new("Later conclusion"));

        // Assert
        await Assert.That(observation.ConcernContentRevisionId).IsEqualTo(revision.Reference);
        await Assert.That(observation.SourcePin).IsSameReferenceAs(pin);
        await Assert.That(observation.SuppliedAuthority).IsEqualTo("verification supplier");
        await Assert.That(observation.RecordedAt!.Value.Offset).IsEqualTo(Samples.At.Offset);
        await Assert.That(observation.ReproductionDate).IsEqualTo(Samples.At.AddDays(-1));
        await Assert.That(observation.Preconditions).IsEqualTo("preconditions");
        await Assert.That(observation.Scope).IsEqualTo("limited scope");
        await Assert.That(later.Id).IsNotEqualTo(observation.Id);
        await Assert.That(later.SuppliedAuthority).IsNull();
        await Assert.That(later.RecordedAt).IsNull();
        await Assert.That(later.SourcePin.CodeReference).IsNull();
    }

    [Test]
    public async Task ReporterAndCapture_RetainSuppliedProvenanceWithoutNormalization()
    {
        // Arrange
        var reporter = new Reporter(" Authored name ", "", null);

        // Act
        var capture = new DocumentCapture(" Exact passage ", "capture supplier");

        // Assert
        await Assert.That(reporter.DisplayName).IsEqualTo(" Authored name ");
        await Assert.That(reporter.Initials).IsEqualTo("");
        await Assert.That(reporter.ExternalSubject).IsNull();
        await Assert.That(capture.Passage).IsEqualTo(" Exact passage ");
        await Assert.That(capture.SuppliedBy).IsEqualTo("capture supplier");
        await Assert.That(new DocumentCapture("passage").SuppliedBy).IsNull();
    }

    /// <summary>
    /// Rejects missing evidence and inconsistent references at construction.
    /// </summary>
    [Test]
    public async Task RequiredEvidenceValues_RejectStructurallyMissingInput()
    {
        // Arrange

        // Act
        Func<Reporter> act = () => new Reporter(" ");

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new ClaimAssessment("")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new ChainOfEventsStep(" ")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new ConcernContent("title", "description", new("custom"),
            chainOfEvents: new([new("explains the concern", "unknown-excerpt")]))).ThrowsExactly<InputRuleException>();
        var excerpt = new CodeExcerpt(new(new("repo"), "commit", "file"), "source", "excerpt");
        await Assert.That(() => new ConcernContent("title", "description", new("custom"),
            codeExcerpts: new([excerpt, excerpt]))).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new DocumentCapture("")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new Citation("")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new ReproductionReport("")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new CodeExcerpt(null!, "source")).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => new CodeReference(new("repo"), "", "file")).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new RepositoryAdmissionScope(null!)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => new RevisionReference(Samples.Scope(), null!)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => new ConcernContent("title", "description", null!)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => new ConcernContent(" ", "description", new("custom"))).ThrowsExactly<InputRuleException>();
        await Assert.That(() => new VerificationObservation(null!, Samples.Revision().Reference, new(new("repo"), "commit"), new("outcome"))).ThrowsExactly<ArgumentNullException>();
    }
}
