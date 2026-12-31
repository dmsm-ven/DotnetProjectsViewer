namespace DotnetProjectsViewer.Models;

public enum GitStatusKind
{
    NotChecked,
    NotInGit,
    UpToDate,
    UpdatesAvailable,
    AccessRequired,
    BranchNotFound,
    DifferentCommits,
    CheckFailed
}

public sealed record GitStatusInfo(GitStatusKind Kind, string Display, string? Details = null)
{
    public static GitStatusInfo NotChecked { get; } = new(GitStatusKind.NotChecked, "Not checked");

    public bool IsSuccess => Kind == GitStatusKind.UpToDate;

    public static GitStatusInfo NotInGit { get; } = new(GitStatusKind.NotInGit, "Not in git");

    public static GitStatusInfo UpToDate { get; } = new(GitStatusKind.UpToDate, "Up to date");

    public static GitStatusInfo UpdatesAvailable { get; } = new(GitStatusKind.UpdatesAvailable, "Updates available");

    public static GitStatusInfo AccessRequired { get; } = new(GitStatusKind.AccessRequired, "Access required");

    public static GitStatusInfo BranchNotFound { get; } = new(GitStatusKind.BranchNotFound, "Branch not found");

    public static GitStatusInfo DifferentCommits { get; } = new(GitStatusKind.DifferentCommits, "Branch differs");

    public static GitStatusInfo CheckFailed(string details) =>
        new(GitStatusKind.CheckFailed, "Check failed", details);
}
