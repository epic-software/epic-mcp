using Epic.Index.Domain;
using Epic.Infra.Hosted.Http;
using Epic.Mcp;

namespace Epic.Index.Data.Remote.Api;

// The failures of the operations beyond the first slice. They are told in words of local Epic and never in words of
// the host, which the first six still pass on.
internal sealed partial class IndexApi
{
    // The longest wait that local Epic passes on. A host is untrusted, and a wait of days helps nobody.
    private static readonly TimeSpan s_longestWait = TimeSpan.FromHours(1);

    // The status, the stated write outcome and, for a conflict, the stated member choose the sentence. Nothing that
    // the host wrote is shown: not its message and not its trace ID.
    private static Exception OwnFailure(HostAnswer answer, IndexApiCall call, IndexApiRefusals words)
    {
        HostFailureBody? stated = Stated(answer);
        WriteOutcome? settled = Settled(stated, call);
        var cause = new HostAnswerException($"The host answered with status {answer.Status}.");
        bool upload = call == IndexApiCall.Upload;
        return answer.Status switch
        {
            400 => new IndexRuleException(words.Invalid, null, cause),
            // A host that refuses the size of a request read none of it, so this leaves no doubt about a write.
            413 => new IndexRuleException("The host refused this request as too large and carried nothing of it out.", null, cause),
            403 => new IndexAccessDeniedException("The host refused this operation for the signed-in person.", cause),
            // An upload that the host refused says itself whether anything of it was stored, as in the first slice.
            404 when upload && settled == WriteOutcome.NotCommitted => new UploadDestinationNotFoundException(words.NotFound),
            404 => new IndexNotFoundException(words.NotFound),
            409 when upload && settled == WriteOutcome.NotCommitted => new UploadConflictException(words.Conflict),
            409 => words.Conflicting(stated?.Member),
            >= 200 and < 300 when call != IndexApiCall.Read => new IndexCommitUnknownException(words.Unconfirmed, cause),
            >= 500 when call != IndexApiCall.Read && settled is null => new IndexCommitUnknownException(words.Unconfirmed, cause),
            429 => Throttled(answer, cause, settled),
            503 => new IndexStorageException("The host cannot use its storage now.", cause) { WriteOutcome = settled },
            _ => new IndexStorageException($"The host answered with status {answer.Status}, which local Epic cannot use.", cause)
            {
                WriteOutcome = settled
            }
        };
    }

    // The time is the one the host named, within bounds: at least a second, so a caller that waits it is never early,
    // and at most an hour.
    private static IndexThrottledException Throttled(HostAnswer answer, Exception cause, WriteOutcome? settled)
    {
        const string Refused = "The host is handling too many requests, so it did not carry this one out.";
        if (answer.RetryAfter is not { } named)
        {
            return new($"{Refused} Try again later.", null, cause) { WriteOutcome = settled };
        }

        long seconds = Math.Clamp((long)Math.Ceiling(named.TotalSeconds), 1, (long)s_longestWait.TotalSeconds);
        return new($"{Refused} Wait {seconds} second{(seconds == 1 ? "" : "s")}, then repeat the call with the same arguments.",
            TimeSpan.FromSeconds(seconds), cause)
        {
            WriteOutcome = settled
        };
    }
}
