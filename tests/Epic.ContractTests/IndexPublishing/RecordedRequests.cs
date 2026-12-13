using System.Collections.Concurrent;
using Epic.Requests;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Takes the records of requests in place of the log, for a test that reads them.
/// </summary>
internal sealed class RecordedRequests : IRequestRecorder
{
    private readonly ConcurrentQueue<RequestRecord> _records = new();

    /// <summary>
    /// Gets the records in the order they came.
    /// </summary>
    internal IReadOnlyCollection<RequestRecord> Records => _records;

    /// <inheritdoc/>
    public void Record(RequestRecord record) => _records.Enqueue(record);
}
