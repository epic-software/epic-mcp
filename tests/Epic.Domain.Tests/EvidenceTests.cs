using Epic.Labs.Findings.Domain;
using Epic.Labs.Findings.Domain.Base;
using Epic.Labs.Findings.Domain.Code;
using Epic.Labs.Findings.Domain.Flag;
using Epic.Labs.Findings.Domain.Verification;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "evidence-contracts")]
public sealed class EvidenceTests
{
    [Fact]
    public void EvidenceList_CopiesSourceAndUsesSequenceEquality()
    {
        var original = new[] { new Citation("first"), new Citation("second") };
        var snapshot = new EvidenceList<Citation>(original);
        original[0] = new("changed");

        Assert.Equal("first", snapshot[0].Reference);
        Assert.Equal(2, snapshot.Count);
        var same = new EvidenceList<Citation>([new("first"), new("second")]);
        Assert.Equal(snapshot, same);
        Assert.Equal(snapshot.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(snapshot, new EvidenceList<Citation>([new("second"), new("first")]));
        Assert.Throws<ArgumentNullException>(() => new EvidenceList<Citation>(null!));
        Assert.Throws<ArgumentException>(() => new EvidenceList<Citation>([null!]));
    }

    [Fact]
    public void OpaqueValues_PreserveExactTextWithoutInventingFormatsOrVocabulary()
    {
        Assert.Equal("author-defined range", new LineRange("author-defined range").Value);
        Assert.Equal("needs another observation", new VerificationOutcome("needs another observation").Value);
        Assert.Equal("same", new FindingId("same").Value);
        Assert.NotEqual<object>(new FindingId("same"), new FlagId("same"));
        Assert.Equal(new FindingId("same"), new FindingId("same"));
        Assert.NotEqual(new FindingId("Same"), new FindingId("same"));
        Assert.Throws<ArgumentException>(() => new FindingId(" "));
        Assert.Throws<ArgumentNullException>(() => new RepositoryKey(null!));
        Assert.Throws<ArgumentException>(() => new Severity(""));
    }

    [Theory]
    [InlineData("Critical", "Critical")]
    [InlineData("high", "High")]
    [InlineData("Medium", "Medium")]
    [InlineData("Low", "Low")]
    public void Severity_UsesTheCanonicalReviewScale(string input, string expected) =>
        Assert.Equal(expected, new Severity(input).Value);

    [Theory]
    [InlineData("major")]
    [InlineData("1")]
    public void Severity_RejectsUnknownLabels(string input) =>
        Assert.Throws<ArgumentException>(() => new Severity(input));

    [Theory]
    [InlineData(ExecutionOutcome.Reproduced)]
    [InlineData(ExecutionOutcome.NotReproduced)]
    [InlineData(ExecutionOutcome.Inconclusive)]
    [InlineData(ExecutionOutcome.Blocked)]
    [InlineData(ExecutionOutcome.NotRun)]
    public void ExecutionRun_RetainsEachSourceOutcomeAndSeparateAttribution(ExecutionOutcome outcome)
    {
        var run = new ExecutionRun(outcome, "execution supplier", "");

        Assert.Equal(outcome, run.Outcome);
        Assert.Equal("execution supplier", run.SuppliedBy);
        Assert.Equal("", run.Output);
        Assert.Null(new ExecutionRun(outcome).Output);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExecutionRun((ExecutionOutcome)999));
    }

    [Fact]
    public void ReproductionPlan_DoesNotFabricateExecutionOrVerification()
    {
        var plan = new ReproductionReport("Run the described check");
        var initialized = new ReproductionReport("Run the described check", new([]), new([]));

        Assert.Null(plan.ExecutionRuns);
        Assert.Null(plan.Verification);
        Assert.Empty(initialized.ExecutionRuns!);
        Assert.Empty(initialized.Verification!);
        Assert.NotEqual(plan, initialized);
    }

    [Fact]
    public void SourcePin_AllowsRepositoryAndCommitWithoutInventingPlacement()
    {
        var repository = new RepositoryKey("repository-a");
        var pin = new SourcePin(repository, "opaque-commit");

        Assert.Null(pin.CodeReference);
        var placement = new CodeReference(repository, "opaque-commit", "src/code.cs", new("authored range"));
        Assert.Same(placement, new SourcePin(repository, "opaque-commit", placement).CodeReference);
        Assert.Throws<ArgumentException>(() => new SourcePin(new("other"), "opaque-commit", placement));
        Assert.Throws<ArgumentException>(() => new SourcePin(repository, "other-commit", placement));
    }

    [Fact]
    public void VerificationObservation_PreservesSuppliedFactsAndDoesNotInferAuthority()
    {
        var revision = Samples.Revision();
        var pin = new SourcePin(new("examined-repository"), "examined-commit");
        var observation = new VerificationObservation(new("observation-a"), revision.Reference, pin, new("Authored conclusion"),
            Samples.At, Samples.At.AddDays(-1), "verification supplier", "preconditions", "limited scope");
        var later = new VerificationObservation(new("observation-b"), revision.Reference, pin, new("Later conclusion"));

        Assert.Equal(revision.Reference, observation.ConcernContentRevisionId);
        Assert.Same(pin, observation.SourcePin);
        Assert.Equal("verification supplier", observation.SuppliedAuthority);
        Assert.Equal(Samples.At.Offset, observation.RecordedAt!.Value.Offset);
        Assert.Equal(Samples.At.AddDays(-1), observation.ReproductionDate);
        Assert.Equal("preconditions", observation.Preconditions);
        Assert.Equal("limited scope", observation.Scope);
        Assert.NotEqual(observation.Id, later.Id);
        Assert.Null(later.SuppliedAuthority);
        Assert.Null(later.RecordedAt);
        Assert.Null(later.SourcePin.CodeReference);
    }

    [Fact]
    public void ReporterAndCapture_RetainSuppliedProvenanceWithoutNormalization()
    {
        var reporter = new Reporter(" Authored name ", "", null);
        var capture = new DocumentCapture(" Exact passage ", "capture supplier");

        Assert.Equal(" Authored name ", reporter.DisplayName);
        Assert.Equal("", reporter.Initials);
        Assert.Null(reporter.ExternalSubject);
        Assert.Equal(" Exact passage ", capture.Passage);
        Assert.Equal("capture supplier", capture.SuppliedBy);
        Assert.Null(new DocumentCapture("passage").SuppliedBy);
    }

    [Fact]
    public void RequiredEvidenceValues_RejectStructurallyMissingInput()
    {
        Assert.Throws<ArgumentException>(() => new Reporter(" "));
        Assert.Throws<ArgumentException>(() => new ClaimAssessment(""));
        Assert.Throws<ArgumentException>(() => new ChainOfEventsStep(" "));
        Assert.Throws<ArgumentException>(() => new ConcernContent("title", "description", new("custom"),
            chainOfEvents: new([new("explains the concern", "unknown-excerpt")])));
        var excerpt = new CodeExcerpt(new(new("repo"), "commit", "file"), "source", "excerpt");
        Assert.Throws<ArgumentException>(() => new ConcernContent("title", "description", new("custom"),
            codeExcerpts: new([excerpt, excerpt])));
        Assert.Throws<ArgumentException>(() => new DocumentCapture(""));
        Assert.Throws<ArgumentException>(() => new Citation(""));
        Assert.Throws<ArgumentException>(() => new ReproductionReport(""));
        Assert.Throws<ArgumentNullException>(() => new CodeExcerpt(null!, "source"));
        Assert.Throws<ArgumentException>(() => new CodeReference(new("repo"), "", "file"));
        Assert.Throws<ArgumentNullException>(() => new RepositoryAdmissionScope(null!));
        Assert.Throws<ArgumentNullException>(() => new RevisionReference(Samples.Scope(), null!));
        Assert.Throws<ArgumentNullException>(() => new ConcernContent("title", "description", null!));
        Assert.Throws<ArgumentException>(() => new ConcernContent(" ", "description", new("custom")));
        Assert.Throws<ArgumentNullException>(() => new VerificationObservation(null!, Samples.Revision().Reference, new(new("repo"), "commit"), new("outcome")));
    }
}
