namespace Platform.Domain;

/// <summary>How big a place is. Only places (a town, resort or port) get climate numbers and local events.</summary>
public static class LocationKinds
{
    public const string Region = "region", Country = "country", Place = "place";
}

/// <summary>A place in OUR location tree (Europe > Mediterranean > Greece > Santorini). Offers point at these by foreign key, so the model works from a closed list.</summary>
public class Location
{
    public string Name { get; set; } = "";
    /// <summary>The place this one is inside; null for a top-level region.</summary>
    public string? Parent { get; set; }
    /// <summary>One of <see cref="LocationKinds"/>: "region" (a grouping, may hold countries), "country" or "place" (a town, resort or port). Only places get climate numbers and local events:
    /// a country is too big to say what is on this week.</summary>
    public string Kind { get; set; } = "region";
    /// <summary>Only places have coordinates (they come from the climate data file).</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}
