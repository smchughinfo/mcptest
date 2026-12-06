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
