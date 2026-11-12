using System.Runtime.CompilerServices;

// Tests exercise tool orchestration with application doubles.
[assembly: InternalsVisibleTo("Epic.UnitTests")]
// Contract tests exercise work-item report handoff without starting a host.
[assembly: InternalsVisibleTo("Epic.ContractTests")]
