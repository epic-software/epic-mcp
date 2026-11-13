using System.Runtime.CompilerServices;

// Tests exercise the rate limiter with a controlled lease.
[assembly: InternalsVisibleTo("Epic.UnitTests")]

// The process fixture composes test-owned modules through the same startup boundary.
[assembly: InternalsVisibleTo("Epic.CompositionHost")]
