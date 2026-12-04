using Microsoft.EntityFrameworkCore;

namespace MemberData.Data;

/// <summary>One row per member: who they belong to and their loyalty tier (in the PARTNER's own word for it).</summary>
public class MemberRow
{
    public string MemberId { get; set; } = "";
    public string PartnerId { get; set; } = "";
    public string Tier { get; set; } = "";
    public List<BookingRow> Bookings { get; set; } = [];
}

/// <summary>One row per past booking. The database keeps the whole history; the API only ever returns the most recent five.</summary>
public class BookingRow
{
    public int Id { get; set; }
    public string MemberId { get; set; } = "";
    public string Destination { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string BookingType { get; set; } = "";
}

public class MemberDataDb(DbContextOptions<MemberDataDb> options) : DbContext(options)
{
    public DbSet<MemberRow> Members => Set<MemberRow>();
    public DbSet<BookingRow> Bookings => Set<BookingRow>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<MemberRow>(e => { e.ToTable("Members"); e.HasKey(m => m.MemberId); });
        b.Entity<BookingRow>(e =>
        {
            e.ToTable("Bookings");
            e.HasOne<MemberRow>().WithMany(m => m.Bookings).HasForeignKey(x => x.MemberId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.MemberId, x.StartDate });
        });
    }
}
