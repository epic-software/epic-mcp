namespace Epic.Infra.Hosted.Addressing;

/// <summary>
/// What a person configures to connect local Epic to a host. Neither value is a secret.
/// </summary>
/// <param name="Address">The address of the host.</param>
/// <param name="ClientId">The client ID that the operator of the host issued for local Epic.</param>
public sealed record HostSettings(HostAddress Address, string ClientId);
