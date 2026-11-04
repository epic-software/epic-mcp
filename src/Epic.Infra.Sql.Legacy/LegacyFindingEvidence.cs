using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Epic.Application.Findings;

namespace Epic.Infra.Sql.Legacy;

/// <summary>Resolves authored evidence from the verified legacy document and its report blocks.</summary>
internal static partial class LegacyFindingEvidence
{
    /// <summary>Maps the retained evidence without inferring missing attribution or execution.</summary>
    internal static EvidencePayloadV1 Read(JsonElement document, JsonElement finding, byte[] report)
    {
        var blocks = ReportBlock().Matches(new UTF8Encoding(false, true).GetString(report))
            .ToDictionary(match => match.Groups["key"].Value, match => match.Groups["text"].Value, StringComparer.Ordinal);
        var representations = Items(document, "textRepresentations")?.ToDictionary(item => Text(item, "key")!, StringComparer.Ordinal);
        string Resolve(JsonElement reference)
        {
            var key = Text(reference, "key") ?? throw new InvalidDataException("Evidence is missing its report block key.");
            if (!blocks.TryGetValue(key, out var value))
                throw new InvalidDataException($"Missing report block '{key}'.");
            if (representations?.TryGetValue(key, out var representation) != true)
                return value;
            if (Text(representation, "encoding") != "json-string")
                throw new InvalidDataException($"Unsupported encoding for report block '{key}'.");
            var decoded = JsonSerializer.Deserialize<string>(value) ?? throw new InvalidDataException($"Empty report block '{key}'.");
            if (!string.Equals(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(decoded))),
                    Text(representation, "sha256"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Digest mismatch for report block '{key}'.");
            return decoded;
        }

        var excerpts = Items(finding, "codeExcerpts")?.Select(excerpt =>
        {
            var code = excerpt.GetProperty("code");
            var ranges = Items(code, "lineRanges");
            var lines = ranges is { Length: > 0 } ? string.Join(", ", ranges.Select(range =>
                FormattableString.Invariant($"{range.GetProperty("startLine").GetInt32()}-{range.GetProperty("endLine").GetInt32()}"))) : null;
            return new CodeExcerptPayload(new(Text(code, "repositoryKey")!, Text(code, "commit")!, Text(code, "path")!, lines),
                Resolve(excerpt.GetProperty("text")), Text(excerpt, "id"));
        }).ToArray();

        var assessment = Object(finding, "claimAssessment");
        var claim = assessment is { } a ? string.Join("\r\n",
            new[] { Text(a, "claimKind"), Text(a, "changeRelationship"), Text(a, "rationale") }.OfType<string>()) : null;
        var chain = Object(finding, "chainOfEvents") is { } events
            ? events.GetProperty("steps").EnumerateArray().Select(step =>
                new ChainOfEventsStepPayload(Resolve(step.GetProperty("explanation")), Text(step, "excerptId"))).ToArray()
            : null;

        var reproduction = Object(finding, "reproductionReport") is { } r ? ReadReproduction(r, Resolve) : null;
        var reporter = Object(finding, "reporter") is { } author
            ? new ReporterPayload(Text(author, "displayName")!, Text(author, "initials"), Text(author, "externalSubject")) : null;
        var citations = Items(finding, "citations");
        if (citations is { Length: > 0 })
            throw new InvalidDataException("This import does not support the legacy citation format.");
        return new(reporter, excerpts, claim, chain, reproduction, citations is null ? null : []);
    }

    private static ReproductionPayload ReadReproduction(JsonElement report, Func<JsonElement, string> resolve)
    {
        var execution = Items(report, "executionRuns");


        var sections = new List<string>();
        if (Object(report, "method") is { } method)
            sections.Add(resolve(method));
        if (Items(report, "instructions") is { } instructions)
            sections.Add(string.Join("\r\n", instructions.Select((step, index) => $"{index + 1}. {resolve(step)}")));
        foreach (var (key, label) in new[] { ("expectedResult", "Expected result"), ("actualResult", "Actual result"),
            ("verificationBoundary", "Verification boundary") })
            if (Object(report, key) is { } reference)
                sections.Add($"{label}\r\n{resolve(reference)}");

        return new(string.Join("\r\n\r\n", sections), execution?.Select(run =>
        {
            var outcome = Text(run, "outcome") switch
            {
                "reproduced" => "Reproduced",
                "not_reproduced" => "NotReproduced",
                "inconclusive" => "Inconclusive",
                "blocked" => "Blocked",
                "not_run" => "NotRun",
                _ => throw new InvalidDataException("Unknown legacy execution outcome.")
            };
            var output = new[] { "standardOutput", "standardError" }.Select(key => Object(run, key))
                .OfType<JsonElement>().Select(resolve).ToArray();
            return new ExecutionPayload(outcome, Text(run, "suppliedBy"), output.Length == 0 ? null : string.Join("\r\n", output));
        }).ToArray());
    }

    private static JsonElement? Object(JsonElement value, string name) =>
        value.TryGetProperty(name, out var property) && property.ValueKind != JsonValueKind.Null ? property : null;

    private static JsonElement[]? Items(JsonElement value, string name) =>
        Object(value, name)?.EnumerateArray().ToArray();

    private static string? Text(JsonElement value, string name) => Object(value, name)?.GetString();

    [GeneratedRegex(@"(?ms)^<!-- epic-text:(?<key>[^\r\n ]+) -->\r\n(?:(?<text>.*?)\r\n)?<!-- /epic-text:\k<key> -->\r?$")]
    private static partial Regex ReportBlock();
}
