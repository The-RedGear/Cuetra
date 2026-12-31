using System.ComponentModel;
using System.Diagnostics;
using Cuetra.Core.Hosting;

namespace Cuetra.Desktop;

/// <summary>
/// Windows Firewall for "OBS on another PC": reads the rules (no admin needed) to say when other PCs are
/// turned away, and adds a rule for Cuetra when you click Let other PCs in. Windows asks you first.
/// </summary>
internal sealed class WindowsNetworkGate(string? program = null) : INetworkGate
{
    const string RuleName = "Cuetra browser sources";
    /// <summary>This Cuetra's program file, or another one to check.</summary>
    string? Program => program ?? Environment.ProcessPath;

    public NetworkGateCheck Check(int port)
    {
        try
        {
            if (Type.GetTypeFromProgID("HNetCfg.FwPolicy2") is not { } type || Program is not { } exe) return NetworkGateCheck.Open;
            dynamic policy = Activator.CreateInstance(type)!;
            int profiles = policy.CurrentProfileTypes;
            var on = false;
            foreach (var p in new[] { FirewallRules.Domain, FirewallRules.Private, FirewallRules.Public })
                if ((profiles & p) != 0 && (bool)policy.FirewallEnabled[p]) on = true;
            var rules = new List<FirewallRule>();
            foreach (dynamic r in policy.Rules)
            {
                string app = r.ApplicationName ?? "";
                int protocol = r.Protocol;   // 6 is TCP, 256 is any
                rules.Add(new FirewallRule(Environment.ExpandEnvironmentVariables(app), (string?)r.LocalPorts ?? "", (int)r.Profiles,
                    (int)r.Direction == 1, (int)r.Action == 1, (bool)r.Enabled, protocol is 6 or 256));
            }
            return FirewallRules.Decide(rules, profiles, on, exe, port);
        }
        catch (Exception) { return NetworkGateCheck.Open; }   // Windows would not say: claim nothing rather than a wrong warning
    }

    public string? Allow(int port)
    {
        if (Program is not { } exe) return "Cuetra could not find its own program file, so it can not ask Windows. Allow Cuetra in Windows Security > Firewall > Allow an app.";
        // Rules that block this Cuetra win over any that allow it, like one made by clicking Cancel when Windows asked.
        var netsh = "netsh advfirewall firewall";
        var inner = $"{netsh} delete rule name=all dir=in program=\"{exe}\" & "
            + $"{netsh} add rule name=\"{RuleName}\" dir=in action=allow program=\"{exe}\" protocol=TCP localport={port} remoteip=localsubnet profile=any";
        try
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/s /c \"" + inner + "\"")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            });
            if (p is null) return "Windows did not start the firewall change. Allow Cuetra in Windows Security > Firewall > Allow an app.";
            if (!p.WaitForExit(30000)) return "Windows took too long to change the firewall. Try Let other PCs in again.";
            return p.ExitCode == 0 ? null : $"Windows could not add the firewall rule (code {p.ExitCode}). Allow Cuetra in Windows Security > Firewall > Allow an app.";
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            return "You said no when Windows asked, so other PCs are still turned away. Click Let other PCs in to ask again.";
        }
        catch (Win32Exception e)
        {
            return $"Windows could not change the firewall ({e.Message}). Allow Cuetra in Windows Security > Firewall > Allow an app.";
        }
    }
}
