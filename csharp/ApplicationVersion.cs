using System;
using System.Globalization;

namespace ParquetSharpRust;

public sealed class ApplicationVersion
{
    public ApplicationVersion(string? createdBy)
    {
        CreatedBy = createdBy ?? string.Empty;
        Application = string.Empty;
        Build = string.Empty;
        BuildInfo = string.Empty;
        PreRelease = string.Empty;
        Unknown = CreatedBy;
        var marker = CreatedBy.IndexOf(" version ", StringComparison.Ordinal);
        if (marker < 0)
        {
            Application = CreatedBy;
            Major = Minor = Patch = 0;
            return;
        }
        Application = CreatedBy.Substring(0, marker);
        var versionStart = marker + " version ".Length;
        var versionEnd = CreatedBy.IndexOf(' ', versionStart);
        var versionText = versionEnd < 0 ? CreatedBy.Substring(versionStart) : CreatedBy.Substring(versionStart, versionEnd - versionStart);
        var prereleaseIndex = versionText.IndexOf('-', StringComparison.Ordinal);
        if (prereleaseIndex >= 0)
        {
            PreRelease = versionText.Substring(prereleaseIndex + 1);
            versionText = versionText.Substring(0, prereleaseIndex);
        }
        var parts = versionText.Split('.');
        if (parts.Length < 2 ||
            !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            Major = Minor = Patch = 0;
            return;
        }
        Major = major;
        Minor = minor;
        Patch = parts.Length > 2 && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch) ? patch : 0;
        if (versionEnd >= 0)
        {
            var buildStart = CreatedBy.IndexOf("(build ", versionEnd, StringComparison.Ordinal);
            if (buildStart >= 0)
            {
                buildStart += "(build ".Length;
                var buildEnd = CreatedBy.IndexOf(')', buildStart);
                Build = buildEnd < 0 ? CreatedBy.Substring(buildStart) : CreatedBy.Substring(buildStart, buildEnd - buildStart);
                BuildInfo = CreatedBy.Substring(versionEnd + 1);
            }
        }
        Unknown = string.Empty;
    }

    public override string ToString() => CreatedBy;
    public readonly string Application;
    public readonly string Build;
    public readonly string BuildInfo;
    public readonly int Major;
    public readonly int Minor;
    public readonly int Patch;
    public readonly string PreRelease;
    public readonly string Unknown;
    private string CreatedBy { get; }
}
