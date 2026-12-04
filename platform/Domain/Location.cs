namespace Platform.Domain;

/// <summary>A place in OUR location tree (Europe > Mediterranean > Greece > Santorini). Offers point at these by foreign key, so the model works from a closed list.</summary>
public class Location
{
    public string Name { get; set; } = "";
    /// <summary>The place this one is inside; null for a top-level region.</summary>
    public string? Parent { get; set; }
}

/// <summary>One stop an offer makes. A cruise has several; a resort has one.</summary>
public class OfferLocation
{
    public int Id { get; set; }
    public string OfferId { get; set; } = "";
    public string Location { get; set; } = "";
}
