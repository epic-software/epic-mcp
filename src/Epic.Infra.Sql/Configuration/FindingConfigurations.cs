using Epic.Labs.Reviews.Domain;
using Epic.Labs.Reviews.Domain.Base;
using Epic.Labs.Reviews.Domain.Code;
using Epic.Labs.Reviews.Domain.Flag;
using Epic.Labs.Reviews.Domain.PullRequests;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Preserves immutable evidence identity while EF tracks the domain revision itself.
/// </summary>
internal sealed class RevisionConfiguration : IEntityTypeConfiguration<ConcernContentRevision>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<ConcernContentRevision> builder)
    {
        builder.ToTable("ContentRevisions", table =>
        {
            table.HasCheckConstraint("CK_ContentRevisions_Schema", "EvidenceSchemaVersion > 0");
            table.HasCheckConstraint("CK_ContentRevisions_Digest", "length(DigestSha256) = 64 AND DigestSha256 NOT GLOB '*[^0-9a-f]*'");
        });
        builder.Property<string>("RepositoryId");
        builder.Property<string>("RevisionId");
        builder.Property<string>("RepositoryKey").IsRequired();
        builder.HasKey("RepositoryId", "RevisionId");
        builder.HasOne<RepositoryRow>().WithMany().HasForeignKey("RepositoryId").OnDelete(DeleteBehavior.Restrict);
        builder.Property(x => x.Reference).HasConversion(value => ReviewJson.Write(value), value => ReviewJson.Read<RevisionReference>(value)).HasColumnName("ReferenceJson");
        builder.Property(x => x.SchemaVersion).HasColumnName("EvidenceSchemaVersion");
        builder.Property(x => x.Content).HasConversion(value => ReviewJson.Write(value), value => ReviewJson.Read<ConcernContent>(value)).HasColumnName("ContentJson");
        builder.Property(x => x.BlockMetadata);
        builder.Property(x => x.Digest).HasColumnName("DigestSha256");
        builder.Property<byte[]>("reportBytes").HasColumnName("ReportBytes").IsRequired();
        builder.Property<string>("Title").IsRequired();
        builder.Property<string>("ShortDescription").IsRequired();
        builder.Property<string>("Severity").IsRequired();
    }
}

/// <summary>
/// Maps Finding identity, evidence and optimistic concurrency without a second aggregate model.
/// </summary>
internal sealed class FindingConfiguration : IEntityTypeConfiguration<Finding>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Finding> builder)
    {
        builder.ToTable("Findings", table =>
        {
            table.HasCheckConstraint("CK_Findings_Version", "Version >= 0");
            table.HasCheckConstraint("CK_Findings_Chronology", "UpdatedUtcTicks >= CreatedUtcTicks");
            table.HasCheckConstraint("CK_Findings_Offsets", "CreatedOffsetMinutes BETWEEN -840 AND 840 AND UpdatedOffsetMinutes BETWEEN -840 AND 840");
        });
        builder.Property(x => x.Id).HasConversion(value => value.Value, value => new FindingId(value)).HasColumnName("FindingId");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Owner).HasConversion(value => value.Value, value => new OwnerReference(value)).HasColumnName("OwnerReference");
        builder.Property(x => x.Origin).HasConversion(value => value.FlagId == null ? "" : value.FlagId.Value,
            value => value == "" ? FindingOrigin.Direct : FindingOrigin.FromAcceptedFlag(new FlagId(value))).HasColumnName("SourceFlagId");
        builder.Ignore(x => x.Repository); builder.Ignore(x => x.InitialContentRevisionId); builder.Ignore(x => x.CurrentContentRevisionId); builder.Ignore(x => x.Notes);
        builder.Property<string>("RepositoryId"); builder.Property<string>("InitialRevisionId"); builder.Property<string>("CurrentRevisionId").IsRequired();
        builder.Property<long>("Version").IsConcurrencyToken();
        builder.HasAlternateKey("RepositoryId", nameof(Finding.Id), "InitialRevisionId");
        builder.Property(x => x.CreatedAt).HasConversion(value => value.UtcTicks, value => new DateTimeOffset(value, TimeSpan.Zero)).HasColumnName("CreatedUtcTicks");
        builder.Property(x => x.UpdatedAt).HasConversion(value => value.UtcTicks, value => new DateTimeOffset(value, TimeSpan.Zero)).HasColumnName("UpdatedUtcTicks");
        builder.Property<short>("CreatedOffsetMinutes"); builder.Property<short>("UpdatedOffsetMinutes");
        builder.HasOne(x => x.InitialContentRevision).WithMany().HasForeignKey("RepositoryId", "InitialRevisionId").OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.CurrentContentRevision).WithMany().HasForeignKey("RepositoryId", "CurrentRevisionId").OnDelete(DeleteBehavior.Restrict);
        builder.HasMany<Note>("notes").WithOne().HasForeignKey(x => x.FindingId);
        builder.Navigation("notes").UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        builder.HasOne<PullRequest>().WithMany().HasForeignKey("RepositoryId", "PullRequestId")
            .HasPrincipalKey(PullRequestConfiguration.RepositoryId, PullRequestConfiguration.PullRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(nameof(Finding.CreatedAt), nameof(Finding.Id)).IsDescending(true, false);
        builder.HasIndex(nameof(Finding.UpdatedAt), nameof(Finding.Id));
    }
}

/// <summary>
/// Maps the annotation owned by the domain Finding and retains its authored order.
/// </summary>
internal sealed class NoteConfiguration : IEntityTypeConfiguration<Note>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<Note> builder)
    {
        builder.ToTable("FindingNotes", table => table.HasCheckConstraint("CK_FindingNotes_Ordinal", "Ordinal >= 0"));
        builder.Property(x => x.Id).HasConversion(value => value.Value, value => new NoteId(value)).HasColumnName("NoteId");
        builder.Property(x => x.FindingId).HasConversion(value => value.Value, value => new FindingId(value));
        builder.Property<int>("Ordinal");
        builder.HasKey(x => new { x.FindingId, x.Id });
        builder.HasIndex("FindingId", "Ordinal").IsUnique();
        builder.Property(x => x.Body);
        builder.Property(x => x.CreatedAt); builder.Property(x => x.UpdatedAt);
        builder.Property(x => x.Placement).HasConversion(value => ReviewJson.Write(value), value => ReviewJson.Read<CodeReference>(value)).HasColumnName("PlacementJson");
    }
}

/// <summary>
/// Binds an operation receipt to the actual Finding entity.
/// </summary>
internal sealed class RegistrationReceiptConfiguration : IEntityTypeConfiguration<RegistrationReceiptRow>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<RegistrationReceiptRow> builder)
    {
        builder.ToTable("FindingRegistrationReceipts", table => table.HasCheckConstraint("CK_FindingRegistrationReceipts_Fingerprint", "length(RequestFingerprint) = 32"));
        builder.HasKey(x => x.OperationKey);
        builder.Property(x => x.FindingId).HasConversion(value => value.Value, value => new FindingId(value));
        builder.HasOne(x => x.Finding).WithOne().HasForeignKey<RegistrationReceiptRow>(x => x.FindingId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// Allocates user-facing numbers independently of aggregate identity.
/// </summary>
internal sealed class FindingDisplayNumberConfiguration : IEntityTypeConfiguration<FindingDisplayNumber>
{
    /// <inheritdoc/>
    public void Configure(EntityTypeBuilder<FindingDisplayNumber> builder)
    {
        builder.ToTable("FindingDisplayNumbers"); builder.HasKey(x => x.Number);
        builder.Property(x => x.FindingId).HasConversion(value => value.Value, value => new FindingId(value));
        builder.HasOne<Finding>().WithOne().HasForeignKey<FindingDisplayNumber>(x => x.FindingId);
    }
}
