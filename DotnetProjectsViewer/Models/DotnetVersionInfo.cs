namespace DotnetProjectsViewer.Models;

public sealed record DotnetVersionInfo(
    string ChannelVersion,
    string LatestRelease,
    DateTime RetrievedAtUtc)
{
    public int MajorVersion =>
        Version.TryParse(ChannelVersion, out Version? version)
            ? version.Major
            : 0;
}
