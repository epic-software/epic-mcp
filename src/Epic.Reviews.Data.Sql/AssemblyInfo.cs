using System.Runtime.CompilerServices;

// Deployment reuses review materialization and change tracking when composing owner models.
[assembly: InternalsVisibleTo("Epic.Database.Migrations")]
// Persistence tests verify aggregate round trips and transactional failures.
[assembly: InternalsVisibleTo("Epic.ContractTests")]
