namespace Cuetra.Core.Hosting;

/// <summary>One Windows Firewall rule, as much as Cuetra needs to know.</summary>
/// <param name="Program">The program it is for, or empty for any program.</param>
/// <param name="Ports">Its local ports, like "18764" or "80,443" or "1000-2000", or empty or "*" for any.</param>
/// <param name="Profiles">The networks it is for: 1 domain, 2 private, 4 public, added up.</param>
/// <param name="Tcp">True when it covers TCP (TCP, or any protocol).</param>
public sealed record FirewallRule(string Program, string Ports, int Profiles, bool Inbound, bool Allow, bool Enabled, bool Tcp);

/// <summary>What Windows does with another PC asking for Cuetra's browser sources.</summary>
/// <param name="Blocked">True when Windows turns other PCs away.</param>
/// <param name="PublicNetwork">True when this PC's network is set to Public.</param>
public sealed record NetworkGateCheck(bool Blocked, bool PublicNetwork, string Said)
{
    public static readonly NetworkGateCheck Open = new(false, false, "");
}

/// <summary>Windows Firewall, seen from Cuetra. The desktop app gives the real one; there is none in tests.</summary>
public interface INetworkGate
{
    /// <summary>Whether other PCs can reach Cuetra on <paramref name="port"/>.</summary>
    NetworkGateCheck Check(int port);

    /// <summary>Asks Windows to let other PCs on this network reach Cuetra on <paramref name="port"/>. Windows asks you first. Returns what went wrong, or null.</summary>
    string? Allow(int port);
}

/// <summary>Windows Firewall's sums, kept out of the Windows code so they can be tested.</summary>
public static class FirewallRules
{
    public const int Domain = 1, Private = 2, Public = 4;

    /// <summary>
    /// Whether Windows lets other PCs reach <paramref name="program"/> on <paramref name="port"/> on the networks in
    /// <paramref name="profiles"/>. A blocking rule wins over an allowing one; with neither, new connections are turned away.
    /// </summary>
    public static NetworkGateCheck Decide(IEnumerable<FirewallRule> rules, int profiles, bool firewallOn, string program, int port)
    {
        var isPublic = (profiles & Public) != 0;
        if (!firewallOn) return NetworkGateCheck.Open with { PublicNetwork = isPublic };
        var matching = rules.Where(r => r.Enabled && r.Inbound && r.Tcp && (r.Profiles & profiles) != 0
            && (r.Program.Length == 0 || SameFile(r.Program, program))
            && Covers(r.Ports, port)).ToList();
        // A rule for any program on any port says nothing about Cuetra in particular.
        matching.RemoveAll(r => r.Program.Length == 0 && (r.Ports.Length == 0 || r.Ports == "*"));
        var network = isPublic ? "Public" : "this";
        if (matching.Any(r => !r.Allow))
            return new(true, isPublic, $"Windows Firewall blocks Cuetra on {network} network, so OBS on another PC gets nothing. Click Let other PCs in and say yes when Windows asks.");
        if (matching.Any(r => r.Allow)) return NetworkGateCheck.Open with { PublicNetwork = isPublic };
        return new(true, isPublic, isPublic
            ? "Windows turns other PCs away: this PC's network is set to Public and Cuetra is not allowed on it. Click Let other PCs in and say yes when Windows asks."
            : "Windows Firewall has not let Cuetra in yet, so OBS on another PC gets nothing. Click Let other PCs in and say yes when Windows asks.");
    }

    static bool SameFile(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>True when a port list like "80,443,1000-2000" holds <paramref name="port"/>. Empty or * is every port.</summary>
    public static bool Covers(string? ports, int port)
    {
        var list = (ports ?? "").Trim();
        if (list.Length == 0 || list == "*") return true;
        foreach (var piece in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dash = piece.IndexOf('-');
            if (dash > 0 && int.TryParse(piece[..dash], out var low) && int.TryParse(piece[(dash + 1)..], out var high))
            {
                if (port >= low && port <= high) return true;
            }
            else if (int.TryParse(piece, out var one) && one == port) return true;
        }
        return false;
    }
}
