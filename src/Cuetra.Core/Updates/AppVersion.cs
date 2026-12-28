using System.Reflection;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Updates;

/// <summary>Alpha, beta, or a full release. The chosen update channel decides which of these a copy may take.</summary>
public enum ReleaseChannel
{
    Alpha = 1,
    Beta = 2,
    Release = 3,
}

/// <summary>
/// Cuetra's version, as the window title and Settings show it. It comes from &lt;Version&gt; in
/// Directory.Build.props, which tools\release.ps1 sets and tags, so the title, the GitHub
/// release and the update check always agree.
/// </summary>
public static class AppVersion
{
    public static string Current { get; } = Of(typeof(AppVersion).Assembly);

    public static ReleaseChannel Channel { get; } =
        ReleaseVersion.TryParse(Current, out var parsed) ? parsed.Channel : ReleaseChannel.Release;

    /// <summary>alpha, beta or release, for the window title and Settings.</summary>
    public static string ChannelName => NameOf(Channel);

    /// <summary>Like 0.1.0-alpha.1 (alpha), for Home, About and Settings.</summary>
    public static string Display => DisplayOf(Current);

    /// <summary>The version string of an assembly, including alpha or beta when it has one.</summary>
    public static string Of(Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(info))
        {
            var plus = info.IndexOf('+');
            var text = (plus >= 0 ? info[..plus] : info).Trim();
            if (ReleaseVersion.TryParse(text, out var parsed)) return parsed.ToString();
        }
        return assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "0.0.0";
    }

    /// <summary>The main window's title: "Cuetra (v0.1.0-alpha.1, alpha)", like Streamer.bot shows its version.</summary>
    public static string WindowTitle(string version) =>
        ReleaseVersion.TryParse(version, out var parsed)
            ? $"Cuetra (v{parsed}, {NameOf(parsed.Channel)})"
            : $"Cuetra (v{version})";

    public static string DisplayOf(string version) =>
        ReleaseVersion.TryParse(version, out var parsed)
            ? $"{parsed} ({NameOf(parsed.Channel)})"
            : version;

    public static string NameOf(ReleaseChannel channel) => channel switch
    {
        ReleaseChannel.Alpha => "alpha",
        ReleaseChannel.Beta => "beta",
        _ => "release",
    };

    /// <summary>Reads alpha, beta or release. Anything else is not a channel.</summary>
    public static bool TryParseChannel(string? text, out ReleaseChannel channel)
    {
        switch ((text ?? "").Trim().ToLowerInvariant())
        {
            case "alpha": channel = ReleaseChannel.Alpha; return true;
            case "beta": channel = ReleaseChannel.Beta; return true;
            case "release": channel = ReleaseChannel.Release; return true;
            default: channel = ReleaseChannel.Release; return false;
        }
    }

    /// <summary>The saved channel, or the stage of this copy when nothing is saved yet.</summary>
    public static ReleaseChannel ChannelOrDefault(string? saved, string current)
    {
        if (TryParseChannel(saved, out var chosen)) return chosen;
        return ReleaseVersion.TryParse(current, out var version) ? version.Channel : ReleaseChannel.Release;
    }

    /// <summary>What the channel dropdown says this choice does.</summary>
    public static string ChannelHelp(ReleaseChannel channel) => channel switch
    {
        ReleaseChannel.Alpha => "Alphas, betas and full releases. Early builds can break.",
        ReleaseChannel.Beta => "Betas and full releases. Alphas stay hidden.",
        _ => "Full releases only. Alphas and betas stay hidden.",
    };
}

/// <summary>
/// A release version: vMAJOR.MINOR.PATCH, optionally -alpha.N or -beta.N.
/// Order: 0.1.0-alpha.1 &lt; 0.1.0-alpha.2 &lt; 0.1.0-beta.1 &lt; 0.1.0 &lt; 0.2.0-alpha.1.
/// </summary>
public readonly record struct ReleaseVersion(int Major, int Minor, int Patch, ReleaseChannel Channel, int Serial) : IComparable<ReleaseVersion>
{
    static readonly Regex Pattern = new(@"^v?(\d{1,6})\.(\d{1,6})\.(\d{1,6})(?:-(alpha|beta)\.(\d{1,6}))?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    public static bool TryParse(string? text, out ReleaseVersion version)
    {
        version = default;
        var m = Pattern.Match((text ?? "").Trim());
        if (!m.Success) return false;
        var channel = m.Groups[4].Success
            ? (m.Groups[4].Value.Equals("alpha", StringComparison.OrdinalIgnoreCase) ? ReleaseChannel.Alpha : ReleaseChannel.Beta)
            : ReleaseChannel.Release;
        var serial = m.Groups[5].Success ? int.Parse(m.Groups[5].Value) : 0;
        if (channel != ReleaseChannel.Release && serial < 1) return false;
        version = new ReleaseVersion(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), channel, serial);
        return true;
    }

    /// <summary>True when a copy set to <paramref name="wanted"/> may take this version as an update.</summary>
    public bool VisibleTo(ReleaseChannel wanted) => Channel switch
    {
        ReleaseChannel.Alpha => wanted == ReleaseChannel.Alpha,
        ReleaseChannel.Beta => wanted is ReleaseChannel.Alpha or ReleaseChannel.Beta,
        _ => true,
    };

    public int CompareTo(ReleaseVersion other)
    {
        if (Major != other.Major) return Major.CompareTo(other.Major);
        if (Minor != other.Minor) return Minor.CompareTo(other.Minor);
        if (Patch != other.Patch) return Patch.CompareTo(other.Patch);
        if (Channel != other.Channel) return Channel.CompareTo(other.Channel);
        return Serial.CompareTo(other.Serial);
    }

    public static bool operator >(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) > 0;
    public static bool operator <(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) < 0;
    public static bool operator >=(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) >= 0;
    public static bool operator <=(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) <= 0;

    public override string ToString() => Channel == ReleaseChannel.Release
        ? $"{Major}.{Minor}.{Patch}"
        : $"{Major}.{Minor}.{Patch}-{AppVersion.NameOf(Channel)}.{Serial}";
}
