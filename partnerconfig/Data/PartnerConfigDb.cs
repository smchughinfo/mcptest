using Microsoft.EntityFrameworkCore;

namespace PartnerConfig.Data;

/// <summary>One row per partner: the settings every partner always has.</summary>
public class PartnerConfigRow
{
    public string PartnerId { get; set; } = "";
    /// <summary>Most recommendations shown per session; null means unlimited.</summary>
    public int? MaxRecommendations { get; set; }
    public int Version { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<PartnerExclusion> Exclusions { get; set; } = [];
}

/// <summary>One row per thing a partner bans. A new exclusion is a new row: no schema change, no deploy.</summary>
public class PartnerExclusion
{
    public int Id { get; set; }
    public string PartnerId { get; set; } = "";
    public string Category { get; set; } = "";   // lower-case, e.g. "cruise"
}

public class PartnerConfigDb(DbContextOptions<PartnerConfigDb> options) : DbContext(options)
{
    public DbSet<PartnerConfigRow> PartnerConfigs => Set<PartnerConfigRow>();
    public DbSet<PartnerExclusion> PartnerExclusions => Set<PartnerExclusion>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<PartnerConfigRow>(e => { e.ToTable("PartnerConfigs"); e.HasKey(p => p.PartnerId); });
        b.Entity<PartnerExclusion>(e =>
        {
            e.ToTable("PartnerExclusions");
            e.HasOne<PartnerConfigRow>().WithMany(p => p.Exclusions).HasForeignKey(x => x.PartnerId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.PartnerId, x.Category }).IsUnique();   // a partner can't ban the same thing twice
        });
    }
}
