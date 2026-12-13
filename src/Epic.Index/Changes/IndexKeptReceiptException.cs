namespace Epic.Index;

/// <summary>
/// Reports that a typed request of Index is committed, and that the receipt that was kept with it cannot be answered
/// again: it cannot be read, or it does not name what the request created.
/// </summary>
/// <remarks>
/// The damage is in the row of the request, so no later send of it gets another answer. That tells it from every other
/// <see cref="IndexStorageException"/>, after which the same request can be sent again later.
/// </remarks>
/// <param name="requestId">ID of the request.</param>
/// <param name="inner">What failed while the receipt was read, or <see langword="null"/> when it was read and names something else.</param>
public sealed class IndexKeptReceiptException(Guid requestId, Exception? inner = null)
    : IndexStorageException($"Request {requestId} is committed, but the receipt that is kept of it is damaged and does not name what it created.", inner);
