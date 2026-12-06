namespace Platform.Domain;

/// <summary>One thing we can sell. Category is the LABEL the catalog team gave it; what it really contains is in Components.</summary>
public class Offer
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Destination { get; set; } = "";
    public string Category { get; set; } = "";          // product label: cruise, resort, ski, city-break, package ... (labels can be wrong or vary)
    public int PricePerPerson { get; set; }
    public int Nights { get; set; }
    public List<OfferComponent> Components { get; set; } = [];
    public List<OfferTag> Tags { get; set; } = [];
    /// <summary>The places this offer actually goes (a cruise has several stops). `Destination` above is only the display headline; matching uses these.</summary>
    public List<OfferLocation> Locations { get; set; } = [];
}

/// <summary>What an offer actually includes (flight, hotel, cruise, car, activity). A bundle has several rows.</summary>
public class OfferComponent
{
    public int Id { get; set; }
    public string OfferId { get; set; } = "";
    public string ComponentType { get; set; } = "";
}

/// <summary>Extra attributes, one row each (e.g. all-inclusive).</summary>
public class OfferTag
{
    public int Id { get; set; }
    public string OfferId { get; set; } = "";
    public string Tag { get; set; } = "";
}

/// <summary>One stop an offer makes. A cruise has several; a resort has one.</summary>
public class OfferLocation
{
    public int Id { get; set; }
    public string OfferId { get; set; } = "";
    public string Location { get; set; } = "";
}
