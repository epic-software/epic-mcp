namespace Epic.Testing;

/// <summary>
/// Names the database of a module that a test composes without opening its storage.
/// </summary>
/// <remarks>
/// A module with storage is created on a database path. A test that only reads the metadata of a module, lists its
/// tools or replaces its storage registrations passes this path. No test creates its folder, so a test that opens
/// the storage after all fails there and never reaches the database of the person who runs the tests.
/// </remarks>
internal static class NoDatabase
{
    /// <summary>
    /// Gets an absolute database path in a folder that no test creates.
    /// </summary>
    /// <value>The path, the same for the whole test run.</value>
    internal static string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "epic-tests-no-database", "epic.db");
}
