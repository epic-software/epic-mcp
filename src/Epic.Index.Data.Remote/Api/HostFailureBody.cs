namespace Epic.Index.Data.Remote.Api;

/// <summary>
/// What a failure answer of the host may state. Every member is optional, because an answer that a gateway or the
/// request pipeline of the host wrote has no body of this form.
/// </summary>
internal sealed record HostFailureBody(string? Message, string? WriteOutcome, string? TraceId, string? Member = null);
