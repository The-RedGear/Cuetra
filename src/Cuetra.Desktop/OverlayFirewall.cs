using System.Diagnostics;
using Cuetra.Presentation;

namespace Cuetra.Desktop;

/// <summary>Reads and changes the Windows Firewall rules for overlay pages on another PC.</summary>
static class OverlayFirewall
{
    public const string RuleName = "Cuetra overlays";

    public static OverlayFirewallKind Check(int port)
    {
        try
        {
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")!)!;
            var profiles = (int)policy.CurrentProfileTypes;
            var on = false;
            foreach (var bit in new[] { 1, 2, 4 })
                if ((profiles & bit) != 0 && (bool)policy.FirewallEnabled[bit]) on = true;
            if (!on) return OverlayFirewallKind.Off;
            // A home network marked Public does not use the private rules, so the other PC stays blocked.
            if ((profiles & 3) == 0) return OverlayFirewallKind.Public;

            var blocked = false;
            var allowed = false;
            foreach (dynamic rule in policy.Rules)
            {
                if (!(bool)rule.Enabled || (int)rule.Direction != 1) continue;
                var ruleProfiles = (int)rule.Profiles;
                if (ruleProfiles != int.MaxValue && (ruleProfiles & profiles) == 0) continue;
                var ports = (string?)rule.LocalPorts ?? "";
                var app = (string?)rule.ApplicationName ?? "";
                var name = (string?)rule.Name ?? "";
                var ours = name.Contains("Cuetra", StringComparison.OrdinalIgnoreCase) || app.Contains("Cuetra", StringComparison.OrdinalIgnoreCase);
                var hitsPort = ports == "*" || ports.Split(',').Any(p => p.Trim() == port.ToString());
                if (!ours && !hitsPort) continue;
                if ((int)rule.Action == 0) blocked = true;
                else if (hitsPort || ours) allowed = true;
            }
            if (blocked) return OverlayFirewallKind.Blocked;
            return allowed ? OverlayFirewallKind.Open : OverlayFirewallKind.NoRule;
        }
        catch (Exception)
        {
            return OverlayFirewallKind.Unknown;
        }
    }

    /// <summary>Null when the rule is in place. Otherwise what to do next.</summary>
    public static string? Allow(int port)
    {
        try
        {
            RemoveBlocks();
            if (Run($"advfirewall firewall delete rule name=\"{RuleName}\"") && Add(port)) return null;
            // Windows asks for permission when this is not already allowed.
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"-NoProfile -Command \"netsh advfirewall firewall delete rule name='{RuleName}'; netsh advfirewall firewall add rule name='{RuleName}' dir=in action=allow protocol=TCP localport={port} profile=private,domain remoteip=localsubnet\"",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var p = Process.Start(start);
            p?.WaitForExit(60_000);
            return Check(port) is OverlayFirewallKind.Open or OverlayFirewallKind.Off ? null : "Windows did not change the firewall. Allow Cuetra for private networks, then try again.";
        }
        catch (Exception ex)
        {
            return $"Windows Firewall could not be changed ({ex.Message}). Allow Cuetra for private networks yourself.";
        }
    }

    static bool Add(int port) => Run($"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP localport={port} profile=private,domain remoteip=localsubnet");

    static void RemoveBlocks()
    {
        try
        {
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2")!)!;
            var drop = new List<string>();
            foreach (dynamic rule in policy.Rules)
            {
                var name = (string?)rule.Name ?? "";
                var app = (string?)rule.ApplicationName ?? "";
                if ((int)rule.Action == 0 && (name.Contains("Cuetra", StringComparison.OrdinalIgnoreCase) || app.Contains("Cuetra", StringComparison.OrdinalIgnoreCase)))
                    drop.Add(name);
            }
            foreach (var name in drop.Distinct()) policy.Rules.Remove(name);
        }
        catch (Exception) { }
    }

    static bool Run(string args)
    {
        using var p = Process.Start(new ProcessStartInfo("netsh", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
        if (p is null) return false;
        p.WaitForExit(15_000);
        return p.ExitCode == 0;
    }
}
