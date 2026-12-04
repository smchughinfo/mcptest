namespace Platform.Intake.Member;

/// <summary>One recent booking, normalized (lower-case) for comparison.</summary>
public record RecentBooking(string Destination, string BookingType);

/// <summary>What the ranking may know about a member, in OUR words: a canonical tier (or null if we could not translate it) and up to 5 recent bookings.</summary>
public record MemberContext(string? Tier, IReadOnlyList<RecentBooking> Recent);
