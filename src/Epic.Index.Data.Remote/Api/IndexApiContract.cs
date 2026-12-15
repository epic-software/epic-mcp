using System.Collections.Frozen;
using System.Text.Json;
using Epic.Index.Data.Remote.Refusals;
using Epic.Index.Domain;
using Epic.Infra.Hosted.Http;

namespace Epic.Index.Data.Remote.Api;

internal sealed partial class IndexApi
{
    /// <summary>
    /// How long local Epic keeps what a host said it offers before it asks again.
    /// </summary>
    /// <remarks>
    /// A host that starts to offer an operation is noticed within this time without a restart of local Epic. An
    /// operation that a host stops offering is refused by the host itself in the meantime.
    /// </remarks>
    internal static readonly TimeSpan ContractKeptFor = TimeSpan.FromMinutes(5);

    // The answer names seventeen operations today. The bound leaves room for a host that offers many more.
    private const int MaximumContractBytes = 64 * 1024;
    private const int NotFound = 404;

    private static readonly FrozenSet<string> s_known = IndexContractOperations.All.ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> s_firstSlice = IndexContractOperations.FirstSlice.ToFrozenSet(StringComparer.Ordinal);

    private static readonly IndexApiRefusals s_contractWords = new(
        "The host refused the question which Index operations it offers.",
        "The host has no answer to the question which Index operations it offers.",
        "The host refused the question which Index operations it offers.");

    private volatile OfferedOperations? _offered;

    /// <summary>
    /// Makes sure that the host offers an operation beyond the first slice, before anything of that operation is sent.
    /// </summary>
    /// <remarks>
    /// The host states what it offers in one answer, which is kept for <see cref="ContractKeptFor"/>. A host without
    /// that answer is a host of the six operations of the first slice. A failure to read the answer is not kept, so
    /// the next operation asks again.
    /// </remarks>
    /// <param name="operation">The operation, by its name in <see cref="IndexContractOperations"/>.</param>
    /// <param name="cancellationToken">Cancels the read of the answer.</param>
    /// <exception cref="IndexRuleException">The host does not state the operation, or speaks a newer contract than this build reads.</exception>
    /// <exception cref="IndexStorageException">The host could not be asked what it offers.</exception>
    internal async Task RequireAsync(string operation, CancellationToken cancellationToken)
    {
        OfferedOperations offered = await OfferedAsync(cancellationToken).ConfigureAwait(false);
        if (offered.IsNewer)
        {
            throw ConnectedMode.Refusal(ConnectedMode.NewerContract);
        }

        if (!offered.Names.Contains(operation))
        {
            throw ConnectedMode.Refusal(ConnectedMode.NotOffered);
        }
    }

    /// <summary>
    /// Tells whether the body that admits a document is within what the host accepts, before the body is made.
    /// </summary>
    /// <param name="document">The values of the body. The content is not looked at.</param>
    /// <param name="size">The size of the content, in bytes.</param>
    /// <param name="cancellationToken">Cancels the read of the answer.</param>
    /// <returns><see langword="true"/> when it fits, or when the host does not say how much it accepts.</returns>
    /// <exception cref="IndexStorageException">The host could not be asked what it offers.</exception>
    internal async Task<bool> HasRoomForAsync(AdmitDocumentBody document, long size, CancellationToken cancellationToken)
    {
        if ((await OfferedAsync(cancellationToken).ConfigureAwait(false)).MaximumWriteBytes is not { } accepted)
        {
            return true;
        }

        // Base64 makes four characters of every three bytes, and the body holds them as they are.
        long content = (size + 2) / 3 * 4;
        return JsonSerializer.SerializeToUtf8Bytes(document with { ContentBase64 = "" }, s_requests).Length + content <= accepted;
    }

    private async Task<OfferedOperations> OfferedAsync(CancellationToken cancellationToken)
    {
        if (_offered is { } kept && clock.GetElapsedTime(kept.ReadAt) < ContractKeptFor)
        {
            return kept;
        }

        (HostConnection connection, SentTokens sent) = Open();
        long asked = clock.GetTimestamp();
        HostAnswer answer = await SendAsync(IndexApiCall.Read,
            () => connection.ReadAsync(IndexApiPaths.Contract, Json, MaximumContractBytes, cancellationToken)).ConfigureAwait(false);
        OfferedOperations offered;
        if (answer.Status == NotFound)
        {
            // A host from before this answer existed. It offers the six operations that every host has.
            offered = new(s_firstSlice, false, null, asked);
        }
        else if (Record<IndexContractVersion>(answer, IndexApiCall.Read, sent, static stated => stated.Version >= 1, static _ => true, s_contractWords)
            .Version > IndexContractOperations.Version)
        {
            // A newer version may have given a known name another meaning and the list another form, so nothing else of
            // the answer is read and nothing beyond the first slice is taken from it.
            offered = new(s_firstSlice, true, null, asked);
        }
        else
        {
            // A null between the names is no name, so the list is not one that this build may read a part of and keep.
            IndexContract contract = Record<IndexContract>(answer, IndexApiCall.Read, sent,
                static contract => contract.Operations.All(static name => name is not null) && contract.MaximumWriteBytes is null or >= 1, static _ => true,
                s_contractWords);
            // A name that this build does not know is an operation it cannot call, so it is left out.
            offered = new(contract.Operations.Where(s_known.Contains).ToFrozenSet(StringComparer.Ordinal), false, contract.MaximumWriteBytes, asked);
        }

        _offered = offered;
        return offered;
    }
}
