using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Ovi.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<UserLogin> UserLogins => Set<UserLogin>();

    /// <summary>Keys that encrypt sign-in cookies, kept in the database so restarts and deploys don't sign everyone out.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Link> Links => Set<Link>();
    public DbSet<Click> Clicks => Set<Click>();
    public DbSet<LinkReport> LinkReports => Set<LinkReport>();
    public DbSet<BlockedSite> BlockedSites => Set<BlockedSite>();
    public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
    public DbSet<BioPage> BioPages => Set<BioPage>();
    public DbSet<BioEntry> BioEntries => Set<BioEntry>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Store and return every DateTime as UTC (maps to Postgres timestamptz).
        builder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var link = modelBuilder.Entity<Link>();
        link.HasIndex(l => l.Code).IsUnique();
        link.Property(l => l.Code).HasMaxLength(32);
        link.Property(l => l.Url).HasMaxLength(2048);
        link.Property(l => l.PasswordHash).HasMaxLength(Ovi.Api.Links.LinkPasswords.MaxHashLength);
        // Soft delete: every query skips deleted links unless it calls IgnoreQueryFilters().
        // The unique index on Code still covers them, so a deleted code is never handed out again.
        link.HasQueryFilter(l => l.DeletedAt == null);
        link.HasOne<User>().WithMany().HasForeignKey(l => l.OwnerId).OnDelete(DeleteBehavior.SetNull);
        // The Links page lists one owner's links, newest first.
        link.HasIndex(l => new { l.OwnerId, l.CreatedAt });
        // Tags live on the row as text[]: they are always read with the link, and a GIN index answers "links with this
        // tag" (Tags @> ARRAY[tag]) without a join table. The check backs up LinkRules.MaxTags in the database.
        link.HasIndex(l => l.Tags).HasMethod("gin");
        link.ToTable(t => t.HasCheckConstraint("CK_Links_Tags_Count", $"cardinality(\"Tags\") <= {Ovi.Api.Links.LinkRules.MaxTags}"));

        var user = modelBuilder.Entity<User>();
        user.HasIndex(u => new { u.Provider, u.ProviderKey });
        user.Property(u => u.Provider).HasMaxLength(16);
        user.Property(u => u.ProviderKey).HasMaxLength(64);
        user.Property(u => u.Name).HasMaxLength(Ovi.Api.Accounts.UserSignIn.MaxNameLength);
        user.Property(u => u.Email).HasMaxLength(320);

        var login = modelBuilder.Entity<UserLogin>();
        // One identity opens one account, whatever two sign-ins at once try to do.
        login.HasKey(l => new { l.Provider, l.ProviderKey });
        login.HasOne<User>().WithMany().HasForeignKey(l => l.UserId).OnDelete(DeleteBehavior.Cascade);
        login.HasIndex(l => l.UserId);
        login.HasIndex(l => l.Email);
        login.Property(l => l.Provider).HasMaxLength(16);
        login.Property(l => l.ProviderKey).HasMaxLength(64);
        login.Property(l => l.Email).HasMaxLength(320);

        var apiKey = modelBuilder.Entity<ApiKey>();
        apiKey.HasOne<User>().WithMany().HasForeignKey(k => k.UserId).OnDelete(DeleteBehavior.Cascade);
        // Every request that sends a personal key looks it up by its hash.
        apiKey.HasIndex(k => k.KeyHash).IsUnique();
        apiKey.HasIndex(k => k.UserId);
        apiKey.Property(k => k.Name).HasMaxLength(ApiKey.MaxNameLength);
        apiKey.Property(k => k.KeyHash).HasMaxLength(64);
        apiKey.Property(k => k.Prefix).HasMaxLength(Ovi.Api.Security.PersonalApiKeys.PrefixLength);

        var bio = modelBuilder.Entity<BioPage>();
        bio.HasOne<User>().WithOne().HasForeignKey<BioPage>(b => b.UserId).OnDelete(DeleteBehavior.Cascade);
        bio.HasIndex(b => b.UserId).IsUnique();
        bio.HasIndex(b => b.Handle).IsUnique();
        bio.Property(b => b.Handle).HasMaxLength(32);
        bio.Property(b => b.Title).HasMaxLength(BioPage.MaxTitleLength);
        bio.Property(b => b.Description).HasMaxLength(BioPage.MaxDescriptionLength);
        bio.HasMany(b => b.Entries).WithOne().HasForeignKey(e => e.BioPageId).OnDelete(DeleteBehavior.Cascade);

        var bioEntry = modelBuilder.Entity<BioEntry>();
        bioEntry.HasIndex(e => new { e.BioPageId, e.Position });
        bioEntry.Property(e => e.Label).HasMaxLength(BioPage.MaxLabelLength);
        bioEntry.Property(e => e.Url).HasMaxLength(Ovi.Api.Links.LinkRules.MaxUrlLength);

        var click = modelBuilder.Entity<Click>();
        click.HasOne<Link>().WithMany().HasForeignKey(c => c.LinkId).OnDelete(DeleteBehavior.Cascade);
        // Stats read one link's clicks in a time range.
        click.HasIndex(c => new { c.LinkId, c.At });
        click.Property(c => c.Referrer).HasMaxLength(Ovi.Api.Links.ClientInfo.MaxReferrerLength);
        click.Property(c => c.Device).HasMaxLength(16);
        click.Property(c => c.Browser).HasMaxLength(32);

        var report = modelBuilder.Entity<LinkReport>();
        report.HasOne<Link>().WithMany().HasForeignKey(r => r.LinkId).OnDelete(DeleteBehavior.Cascade);
        report.Property(r => r.Reason).HasMaxLength(LinkReport.MaxReasonLength);
        report.Property(r => r.Resolution).HasMaxLength(LinkReport.MaxReasonLength);
        report.Property(r => r.Details).HasMaxLength(LinkReport.MaxDetailsLength);
        // The admin queue and the per-link cap only look at open reports, so index just those rows.
        report.HasIndex(r => r.LinkId).HasFilter("\"ResolvedAt\" IS NULL");

        var blockedSite = modelBuilder.Entity<BlockedSite>();
        blockedSite.HasIndex(b => b.Host).IsUnique();
        blockedSite.Property(b => b.Host).HasMaxLength(BlockedSite.MaxHostLength);
        blockedSite.Property(b => b.Reason).HasMaxLength(BlockedSite.MaxReasonLength);
    }
}

internal class UtcDateTimeConverter() : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTime, DateTime>(
    v => v.ToUniversalTime(),
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
