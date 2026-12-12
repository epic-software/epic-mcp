namespace Epic.Infra.Hosted.Addressing;

/// <summary>
/// What connects local Epic to a host. No value is a secret.
/// </summary>
/// <param name="Address">The address of the host, as the person configured it.</param>
/// <param name="ClientId">The client ID that the operator of the host issued for local Epic.</param>
/// <param name="SignInCommand">
/// The command line that signs the person in to this host, as the program that runs local Epic offers it. A person is
/// shown it when a sign-in is required.
/// </param>
public sealed record HostSettings(HostAddress Address, string ClientId, string SignInCommand);
