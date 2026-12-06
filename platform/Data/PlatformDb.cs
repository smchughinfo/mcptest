using Microsoft.EntityFrameworkCore;
using Platform.Domain;

namespace Platform.Data;

public class PlatformDb(DbContextOptions<PlatformDb> options) : DbContext(options)
{
    public DbSet<MemberProfile> MemberProfiles => Set<MemberProfile>();
    public DbSet<Offer> Offers => Set<Offer>();
    public DbSet<OfferComponent> OfferComponents => Set<OfferComponent>();
    public DbSet<OfferTag> OfferTags => Set<OfferTag>();
    public DbSet<VocabularyTerm> Terms => Set<VocabularyTerm>();
    public DbSet<PartnerTermMap> PartnerTermMaps => Set<PartnerTermMap>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<OfferLocation> OfferLocations => Set<OfferLocation>();
    public DbSet<LocationClimate> Climate => Set<LocationClimate>();
    public DbSet<LocalEvent> Events => Set<LocalEvent>();
    public DbSet<EventRun> EventRuns => Set<EventRun>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<MemberProfile>().HasIndex(m => new { m.Issuer, m.Subject }).IsUnique();
        b.Entity<Offer>(e =>
        {
            e.HasKey(o => o.Id);
            e.HasMany(o => o.Components).WithOne().HasForeignKey(c => c.OfferId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(o => o.Tags).WithOne().HasForeignKey(t => t.OfferId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(o => o.Locations).WithOne().HasForeignKey(l => l.OfferId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<OfferTag>().HasIndex(t => new { t.OfferId, t.Tag }).IsUnique();   // no duplicate tags on one offer

        // The location tree: each place may sit inside another (Santorini in Greece in the Mediterranean in Europe); offers stop at places.
        b.Entity<Location>(e => { e.HasKey(l => l.Name); e.HasOne<Location>().WithMany().HasForeignKey(l => l.Parent); });
        b.Entity<OfferLocation>(e => { e.HasOne<Location>().WithMany().HasForeignKey(l => l.Location); e.HasIndex(l => new { l.OfferId, l.Location }).IsUnique(); });

        b.Entity<LocationClimate>(e => { e.ToTable("LocationClimate"); e.HasOne<Location>().WithMany().HasForeignKey(c => c.Location); e.HasIndex(c => new { c.Location, c.Month }).IsUnique(); });

        // Local events: filled at start from the job's files (Events/EventImport.cs). Kind is a Terms row of kind "event", checked at import (not a foreign key: the import validates and drops, it never fails the whole load).
        b.Entity<LocalEvent>(e => { e.ToTable("LocalEvents"); e.HasOne<Location>().WithMany().HasForeignKey(x => x.Location); e.HasIndex(x => new { x.Location, x.StartDate }); });
        b.Entity<EventRun>(e => { e.ToTable("EventRuns"); e.HasOne<Location>().WithMany().HasForeignKey(x => x.Location); });

        // The canonical vocabulary: offers may only use words from it (foreign keys), and so may partner translations.
        b.Entity<VocabularyTerm>(e => { e.ToTable("Terms"); e.HasKey(t => t.Term); });
        b.Entity<OfferComponent>().HasOne<VocabularyTerm>().WithMany().HasForeignKey(c => c.ComponentType);
        b.Entity<OfferTag>().HasOne<VocabularyTerm>().WithMany().HasForeignKey(t => t.Tag);
        b.Entity<PartnerTermMap>(e =>
        {
            e.HasOne<VocabularyTerm>().WithMany().HasForeignKey(m => m.CanonicalTerm);
            e.HasIndex(m => new { m.PartnerId, m.PartnerTerm }).IsUnique();       // one meaning per partner word
        });
    }
}
