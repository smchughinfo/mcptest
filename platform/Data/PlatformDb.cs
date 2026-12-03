using Microsoft.EntityFrameworkCore;
using Platform.Domain;

namespace Platform.Data;

public class PlatformDb(DbContextOptions<PlatformDb> options) : DbContext(options)
{
    public DbSet<MemberProfile> MemberProfiles => Set<MemberProfile>();
    public DbSet<Offer> Offers => Set<Offer>();
    public DbSet<OfferComponent> OfferComponents => Set<OfferComponent>();
    public DbSet<OfferTag> OfferTags => Set<OfferTag>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<MemberProfile>().HasIndex(m => new { m.Issuer, m.Subject }).IsUnique();
        b.Entity<Offer>(e =>
        {
            e.HasKey(o => o.Id);
            e.HasMany(o => o.Components).WithOne().HasForeignKey(c => c.OfferId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(o => o.Tags).WithOne().HasForeignKey(t => t.OfferId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<OfferTag>().HasIndex(t => new { t.OfferId, t.Tag }).IsUnique();   // no duplicate tags on one offer
    }
}
