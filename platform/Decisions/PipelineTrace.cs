namespace Platform.Decisions;

public record DroppedOffer(string Id, string Why);
public record PipelineStep(string Name, int Before, int After, IReadOnlyList<DroppedOffer> Dropped);
public record RankedOffer(string Id, int Points, IReadOnlyList<string> Reasons);

/// <summary>The pipeline's own account of what it did, written by the code that did it: what each step removed and why, and the ranking.</summary>
public record PipelineTrace(IReadOnlyList<string> Considered, IReadOnlyList<PipelineStep> Steps, IReadOnlyList<RankedOffer> Ranking, IReadOnlyList<string> Shown);
