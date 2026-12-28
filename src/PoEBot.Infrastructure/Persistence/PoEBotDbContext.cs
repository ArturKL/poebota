using Microsoft.EntityFrameworkCore;

namespace PoEBot.Infrastructure.Persistence;

public sealed class PoEBotDbContext : DbContext
{
    public PoEBotDbContext(DbContextOptions<PoEBotDbContext> options)
        : base(options)
    {
    }

    public DbSet<SearchProfileRecord> SearchProfiles => Set<SearchProfileRecord>();
    public DbSet<SearchPollingStateRecord> SearchPollingStates => Set<SearchPollingStateRecord>();
    public DbSet<ProfileSeenListingRecord> ProfileSeenListings => Set<ProfileSeenListingRecord>();
    public DbSet<OfferListingRecord> OfferListings => Set<OfferListingRecord>();
    public DbSet<DryRunDecisionRecord> DryRunDecisions => Set<DryRunDecisionRecord>();
    public DbSet<TravelActionRecord> TravelActions => Set<TravelActionRecord>();
    public DbSet<InDemandObservationRecord> InDemandObservations => Set<InDemandObservationRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SearchProfileRecord>(entity =>
        {
            entity.ToTable("SearchProfiles");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.LeagueId).HasMaxLength(200).IsRequired();
            entity.Property(x => x.SourceUrl).IsRequired();
            entity.Property(x => x.QueryJson).IsRequired();
            entity.Property(x => x.PolicyCurrency).HasMaxLength(100).IsRequired();
            entity.Property(x => x.CreatedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.HasIndex(x => new { x.OwnerId, x.SourceId, x.LeagueId });
        });

        modelBuilder.Entity<SearchPollingStateRecord>(entity =>
        {
            entity.ToTable("SearchPollingStates");
            entity.HasKey(x => x.SearchProfileId);
            entity.Property(x => x.LastError).HasMaxLength(2000);
            entity.Property(x => x.LastWarning).HasMaxLength(2000);
            entity.Property(x => x.BaselineCutoffUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.LastAttemptAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.LastSuccessAtUtc).HasUtcDateTimeOffsetConversion();
            entity.HasOne(x => x.SearchProfile)
                .WithOne(x => x.PollingState)
                .HasForeignKey<SearchPollingStateRecord>(x => x.SearchProfileId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProfileSeenListingRecord>(entity =>
        {
            entity.ToTable("ProfileSeenListings");
            entity.HasKey(x => new { x.SearchProfileId, x.ListingId });
            entity.Property(x => x.ListingId).HasMaxLength(256).IsRequired();
            entity.Property(x => x.SeenAtUtc).HasUtcDateTimeOffsetConversion();
            entity.HasOne(x => x.SearchProfile)
                .WithMany()
                .HasForeignKey(x => x.SearchProfileId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OfferListingRecord>(entity =>
        {
            entity.ToTable("OfferListings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SourceId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.LeagueId).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ListingId).HasMaxLength(256).IsRequired();
            entity.Property(x => x.ItemName).HasMaxLength(300);
            entity.Property(x => x.BaseType).HasMaxLength(200);
            entity.Property(x => x.PriceCurrency).HasMaxLength(100);
            entity.Property(x => x.Seller).HasMaxLength(300);
            entity.Property(x => x.Method).HasMaxLength(100);
            entity.Property(x => x.StashName).HasMaxLength(300);
            entity.Property(x => x.RawJson).IsRequired();
            entity.Property(x => x.IndexedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.FirstObservedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.HasIndex(x => new { x.OwnerId, x.SourceId, x.LeagueId, x.ListingId }).IsUnique();
            entity.HasIndex(x => new { x.OwnerId, x.FirstObservedAtUtc });
        });

        modelBuilder.Entity<DryRunDecisionRecord>(entity =>
        {
            entity.ToTable("DryRunDecisions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.PolicyCurrency).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Outcome).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.ReasonsJson).IsRequired();
            entity.Property(x => x.EvaluatedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.HasIndex(x => new { x.OfferListingId, x.SearchProfileId }).IsUnique();
            entity.HasOne(x => x.OfferListing)
                .WithMany(x => x.Decisions)
                .HasForeignKey(x => x.OfferListingId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.SearchProfile)
                .WithMany()
                .HasForeignKey(x => x.SearchProfileId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TravelActionRecord>(entity =>
        {
            entity.ToTable("TravelActions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.QueryJson).IsRequired();
            entity.Property(x => x.ExpectedSourceId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.ExpectedLeagueId).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ExpectedListingId).HasMaxLength(256).IsRequired();
            entity.Property(x => x.ExpectedItemName).HasMaxLength(300);
            entity.Property(x => x.ExpectedBaseType).HasMaxLength(200);
            entity.Property(x => x.ExpectedPriceCurrency).HasMaxLength(100).IsRequired();
            entity.Property(x => x.ExpectedSeller).HasMaxLength(300);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(40);
            entity.Property(x => x.StopCode).HasConversion<string>().HasMaxLength(60);
            entity.Property(x => x.TeleportAcceptedBy).HasConversion<string>().HasMaxLength(30);
            entity.Property(x => x.ExpectedIndexedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.CreatedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.StartedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.CompletedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.InitialAttemptStartedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.InDemandObservedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.ContinueAttemptStartedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.Property(x => x.TeleportAcceptedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.HasIndex(x => new { x.OwnerId, x.AccountId })
                .IsUnique()
                .HasFilter("\"IsActive\" = 1");
            entity.HasIndex(x => new { x.OwnerId, x.CreatedAtUtc });
            entity.HasIndex(x => new { x.OwnerId, x.AccountId, x.Status });
            entity.HasIndex(x => x.OfferListingId);
        });

        modelBuilder.Entity<InDemandObservationRecord>(entity =>
        {
            entity.ToTable("InDemandObservations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            entity.Property(x => x.ObservedAtUtc).HasUtcDateTimeOffsetConversion();
            entity.HasIndex(x => new { x.OfferListingId, x.AccountId, x.ObservedAtUtc });
            entity.HasIndex(x => x.TravelActionId);
            entity.HasOne(x => x.TravelAction)
                .WithMany(x => x.Observations)
                .HasForeignKey(x => x.TravelActionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
