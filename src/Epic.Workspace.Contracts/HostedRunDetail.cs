namespace Epic.Workspace.Contracts;

/// <summary>
/// Holds one automated run of a hosted repository with the jobs of its latest attempt.
/// </summary>
/// <remarks>
/// Equality compares <see cref="Jobs"/> by reference, so two details with the same jobs in two arrays are not equal.
/// </remarks>
/// <param name="Run">The run as the provider stated it before its jobs were read.</param>
/// <param name="Jobs">
/// Every job of the attempt that <paramref name="Run"/> names as the provider lists them, each once, in the order of the
/// provider. When only a part of the run was run again, a job that was not run again keeps the outcome of the attempt it
/// ran in.
/// </param>
public sealed record HostedRunDetail(HostedRun Run, HostedRunJob[] Jobs);
