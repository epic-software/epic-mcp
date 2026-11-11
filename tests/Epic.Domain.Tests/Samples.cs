using System.Text;
using Epic.Labs.Findings.Domain;
using Epic.Labs.Findings.Domain.Base;
using Epic.Labs.Findings.Domain.Code;
using Epic.Labs.Findings.Domain.Flag;

namespace Epic.Domain.Tests;

internal static class Samples
{
    internal static readonly DateTimeOffset At = new(2026, 11, 2, 10, 15, 0, TimeSpan.FromHours(1));
    internal static RepositoryAdmissionScope Scope(string key = "repository-a") => new(new(key));
    internal static ConcernContent Content(string title = "Concern", EvidenceList<CodeExcerpt>? excerpts = null,
        EvidenceList<Citation>? citations = null, Reporter? reporter = null, ReproductionReport? reproduction = null) =>
        new(title, "Evidence description", new("Medium"), reporter, excerpts,
            new("Claim"), new([new("Cause then effect")]), reproduction, citations);
    internal static ConcernContentRevision Revision(string id = "revision-a", string repository = "repository-a",
        ConcernContent? content = null, string report = "Exact report\r\n", string? blocks = null, int schema = 1) =>
        new(new(Scope(repository), new(id)), schema, content ?? Content(), Encoding.UTF8.GetBytes(report), blocks);
    internal static Flag Flag() => Epic.Labs.Findings.Domain.Flag.Flag.Raise(new("flag-a"), new("owner-a"), Revision(), At, "raising supplier");
    internal static Finding Finding() => Epic.Labs.Findings.Domain.Finding.CreateDirect(new("finding-a"), new("owner-a"), Revision(), At);
}
