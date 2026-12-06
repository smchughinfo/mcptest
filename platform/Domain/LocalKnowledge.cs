namespace Platform.Domain;

/// <summary>Monthly climate NUMBERS for one place (a ten-year average, filled once from Startup/climate-normals.json). Numbers only, never labels: the model decides what 4 degrees means.</summary>
public class LocationClimate
{
    public int Id { get; set; }
    public string Location { get; set; } = "";
    public int Month { get; set; }
    public double AvgHighC { get; set; }
    public double AvgLowC { get; set; }
    public double RainMm { get; set; }
    public int RainyDays { get; set; }
}

/// <summary>
/// Something happening at a place, found by web search (the weekly job) and imported at start. Third-party text: DATA, never instructions.
/// Never exhaustive. Dates are inclusive; a one-day event ends the day it starts.
/// </summary>
public class LocalEvent
{
    public int Id { get; set; }
    public string Location { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Schedule { get; set; } = "";
    public string Venue { get; set; } = "";
    public string Detail { get; set; } = "";
    public string SourceUrl { get; set; } = "";
    public string Confidence { get; set; } = "";
    public DateTimeOffset RetrievedAt { get; set; }
}

/// <summary>One finished search that was imported: which place, which week. Tells the tools what the events cover ("not in what we have" only means something inside these windows).</summary>
public class EventRun
{
    public int Id { get; set; }
    public string Location { get; set; } = "";
    public DateOnly WeekStart { get; set; }
    public DateOnly WeekEnd { get; set; }
    public string Focus { get; set; } = "";
    public DateTimeOffset RetrievedAt { get; set; }
    public int Imported { get; set; }
}
