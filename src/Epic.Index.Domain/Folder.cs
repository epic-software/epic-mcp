namespace Epic.Index.Domain;

/// <summary>
/// Groups documents at a single level of the index.
/// </summary>
public sealed class Folder
{
    /// <summary>
    /// Keeps folder identity independent of its display name.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// The longest name a new folder may have, in characters. A list of sources is one answer, so what one entry adds
    /// to it has a bound.
    /// </summary>
    public const int MaximumNameLength = 255;

    /// <summary>
    /// Gives documents a readable grouping in the index catalog.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Keeps folder labels subject to the same naming rules as uploads.
    /// </summary>
    /// <exception cref="IndexRuleException">The name breaks a naming rule or is longer than <see cref="MaximumNameLength"/>.</exception>
    internal Folder(string name)
    {
        UploadName.Validate(name, nameof(name));
        if (name.Length > MaximumNameLength)
        {
            throw new IndexRuleException($"Use a folder name of up to {MaximumNameLength} characters.", nameof(name));
        }

        Id = Guid.NewGuid();
        Name = name;
    }
}
