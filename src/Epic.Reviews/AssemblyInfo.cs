using System.Runtime.CompilerServices;

// Contract tests verify persisted review workflows through internal application services.
[assembly: InternalsVisibleTo("Epic.ContractTests")]

// Tests exercise application workflows with storage and provider doubles.
[assembly: InternalsVisibleTo("Epic.UnitTests")]

// The SQL adapter implements Reviews-owned storage ports without publishing implementation services.
[assembly: InternalsVisibleTo("Epic.Reviews.Data.Sql")]

// The composition root registers Reviews services and tool handlers.
[assembly: InternalsVisibleTo("Epic.Modules.Reviews")]

// The transport-free composition root selects internal application implementations.
[assembly: InternalsVisibleTo("Epic.Reviews.Composition")]

// The owning acceptance suite verifies real policy and persistence without transport.
[assembly: InternalsVisibleTo("Epic.Reviews.Tests")]
