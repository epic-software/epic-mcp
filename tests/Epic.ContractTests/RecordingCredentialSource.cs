using Epic.Workspace.Contracts;

namespace Epic.ContractTests;

/// <summary>
/// Issues one credential for every hosted read, as a custom host with a credential per connection does, and
/// remembers each credential the reader reports as refused.
/// </summary>
internal sealed class RecordingCredentialSource(ProviderCredential issued) : IProviderCredentials
{
    /// <summary>
    /// The credential every read is sent with.
    /// </summary>
    internal ProviderCredential Issued { get; } = issued;

    /// <summary>
    /// The credentials that were reported as refused, in the order of the reports.
    /// </summary>
    internal List<ProviderCredential> Refusals { get; } = [];

    /// <summary>
    /// What a credential was asked for, in the order of the reads.
    /// </summary>
    internal List<ProviderCredentialRequest> Requests { get; } = [];

    public ProviderCredential ForHost(string provider) =>
        throw new InvalidOperationException("A hosted read never uses the host grant.");

    public ProviderCredential ForConnection(WorkspaceProviderConnection connection) =>
        throw new InvalidOperationException("A hosted read asks with its access and its repositories.");

    public bool IsConfigured(string provider) => false;

    public ValueTask<ProviderCredential> ForConnectionAsync(ProviderCredentialRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return ValueTask.FromResult(Issued);
    }

    public void Refused(ProviderCredential credential) => Refusals.Add(credential);
}
