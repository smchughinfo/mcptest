using Microsoft.EntityFrameworkCore;
using Platform.Domain;

namespace Platform.Data;

public class PlatformDb(DbContextOptions<PlatformDb> options) : DbContext(options)
{
    public DbSet<MemberProfile> MemberProfiles => Set<MemberProfile>();

    protected override void OnModelCreating(ModelBuilder b) =>
        b.Entity<MemberProfile>().HasIndex(m => new { m.Issuer, m.Subject }).IsUnique();
}
