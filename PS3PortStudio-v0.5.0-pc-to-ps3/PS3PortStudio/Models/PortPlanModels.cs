namespace PS3PortStudio.Models;

public enum PortTaskStatus
{
    Pending,
    InProgress,
    Done,
    Skipped
}

/// <summary>Importance of a port task.</summary>
public enum PortTaskPriority
{
    Low,
    Normal,
    High,
    Critical
}

/// <summary>A single task in the porting plan (the migration checklist).</summary>
public sealed class PortTask
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Category { get; set; } = "";
    public PortTaskStatus Status { get; set; } = PortTaskStatus.Pending;
    public PortTaskPriority Priority { get; set; } = PortTaskPriority.Normal;
    /// <summary>Source finding this task was derived from, if any.</summary>
    public string? SourceFile { get; set; }
    public bool IsCustom { get; set; }
}

/// <summary>The persisted porting plan for a project (portplan.json).</summary>
public sealed class PortPlan
{
    public string ProjectName { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<PortTask> Tasks { get; set; } = [];

    public int DoneCount => Tasks.Count(t => t.Status == PortTaskStatus.Done);
    public int SkippedCount => Tasks.Count(t => t.Status == PortTaskStatus.Skipped);
    public int TotalCount => Tasks.Count;
    public double ProgressPercent => TotalCount == 0 ? 0 : Math.Round((DoneCount + SkippedCount) * 100.0 / TotalCount, 0);
}
