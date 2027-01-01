namespace Epic.Reviews.Live;

/// <summary>Where a finding stands at the commit that was checked, in a form that another program can read.</summary>
/// <remarks>
/// The location of a finding is text for a reader. A program that holds the same bytes finds the code with this record,
/// without a clone. Every value is read from the commit. What is not known is left out and never filled in.
/// </remarks>
/// <param name="Commit">The checked commit in full and in lowercase. The path, the lines and the hash are of this commit.</param>
/// <param name="Path">The file relative to the root of the Git repository, as Git spells it.</param>
/// <param name="FirstLine">The first line, counted from 1, or null for the file as a whole.</param>
/// <param name="LastLine">The last line, itself included, or null for the file as a whole.</param>
/// <param name="FileHash">The SHA-256 of the bytes that the commit holds for the file, in lowercase hexadecimal digits.</param>
/// <param name="Artifact">The declaration at the place, taken over unchanged from what named it, or null.</param>
public sealed record FindingPlace(string Commit, string Path, int? FirstLine, int? LastLine, string? FileHash,
    ArtifactReference? Artifact = null);

/// <summary>A declaration as a code catalogue names it. Epic never makes one itself.</summary>
/// <param name="Id">The identifier of the declaration in that catalogue.</param>
/// <param name="Key">The name by which the catalogue finds the declaration again.</param>
/// <param name="Hash">The hash that the catalogue gives the declaration.</param>
/// <param name="Commit">The commit at which the catalogue read it.</param>
public sealed record ArtifactReference(string Id, string Key, string Hash, string Commit);
