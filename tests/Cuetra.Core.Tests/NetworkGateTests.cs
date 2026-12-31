using Cuetra.Core.Hosting;
using Cuetra.Presentation;
using Xunit;

namespace Cuetra.Core.Tests;

/// <summary>OBS on another PC: Cuetra says when Windows Firewall still turns other PCs away, and asks Windows to let them in.</summary>
public class NetworkGateTests
{
    const string Exe = @"C:\Shows\Cuetra Alpha\Cuetra.exe";
    static FirewallRule Rule(string program, bool allow, int profiles = FirewallRules.Public, string ports = "", bool enabled = true, bool inbound = true, bool tcp = true) =>
        new(program, ports, profiles, inbound, allow, enabled, tcp);

    [Fact]
    public void A_Public_network_with_no_rule_for_this_Cuetra_turns_other_PCs_away()
    {
        // Like the streamer's PC: rules for other copies of Cuetra, none for the one that runs.
        var rules = new[] { Rule(@"C:\Dev\Cuetra\bin\Release\Cuetra.exe", allow: true) };
        var check = FirewallRules.Decide(rules, FirewallRules.Public, firewallOn: true, Exe, 18764);
        Assert.True(check.Blocked);
        Assert.True(check.PublicNetwork);
        Assert.Contains("set to Public", check.Said);
        Assert.Contains("Let other PCs in", check.Said);

        Assert.False(FirewallRules.Decide([Rule(Exe.ToUpperInvariant(), allow: true)], FirewallRules.Public, true, Exe, 18764).Blocked);
        Assert.False(FirewallRules.Decide([Rule("", allow: true, ports: "18000-19000")], FirewallRules.Public, true, Exe, 18764).Blocked);
        Assert.False(FirewallRules.Decide(rules, FirewallRules.Public, firewallOn: false, Exe, 18764).Blocked);
    }

    [Fact]
    public void Only_rules_for_this_network_port_and_direction_count_and_a_block_wins()
    {
        Assert.True(FirewallRules.Decide([Rule(Exe, allow: true, profiles: FirewallRules.Private)], FirewallRules.Public, true, Exe, 18764).Blocked);
        Assert.True(FirewallRules.Decide([Rule(Exe, allow: true, enabled: false)], FirewallRules.Public, true, Exe, 18764).Blocked);
        Assert.True(FirewallRules.Decide([Rule(Exe, allow: true, inbound: false)], FirewallRules.Public, true, Exe, 18764).Blocked);
        Assert.True(FirewallRules.Decide([Rule(Exe, allow: true, ports: "80,443")], FirewallRules.Public, true, Exe, 18764).Blocked);
        Assert.True(FirewallRules.Decide([Rule(Exe, allow: true, tcp: false)], FirewallRules.Public, true, Exe, 18764).Blocked);
        // A rule for every program on every port says nothing about Cuetra.
        Assert.True(FirewallRules.Decide([Rule("", allow: true)], FirewallRules.Public, true, Exe, 18764).Blocked);

        // Clicking Cancel when Windows asked leaves a blocking rule, and that wins over an allowing one.
        var check = FirewallRules.Decide([Rule(Exe, allow: true, profiles: 7), Rule(Exe, allow: false)], FirewallRules.Public, true, Exe, 18764);
        Assert.True(check.Blocked);
        Assert.Contains("blocks Cuetra on Public network", check.Said);
        Assert.Contains("blocks Cuetra on this network", FirewallRules.Decide([Rule(Exe, allow: false, profiles: 2)], FirewallRules.Private, true, Exe, 18764).Said);

        Assert.True(FirewallRules.Covers("80, 18764", 18764));
        Assert.True(FirewallRules.Covers("*", 1));
        Assert.False(FirewallRules.Covers("18765-18800", 18764));
    }

    sealed class FakeGate : INetworkGate
    {
        public bool Allowed;
        public int Asked;
        public NetworkGateCheck Check(int port) => Allowed ? NetworkGateCheck.Open with { PublicNetwork = true }
            : new(true, true, "Windows turns other PCs away: this PC's network is set to Public.");
        public string? Allow(int port) { Asked++; Allowed = true; return null; }
    }

    [Fact]
    public async Task The_switch_shows_the_block_and_Let_other_PCs_in_asks_Windows()
    {
        var (session, _, ui, d) = await PresentationTests.Open();
        await using (session) using (d)
        {
            var gate = new FakeGate();
            session.Host.Gate = gate;
            session.Host.Overlay.OtherPcsBind = System.Net.IPAddress.Loopback;   // no Windows Firewall prompt from a test
            var page = new PngTuberPage(session, ui);
            page.OnShown();
            Assert.False(page.OtherPcsGate.IsBlocked);   // off: nothing to say

            page.OtherPcs = true;
            Assert.Contains("set to Public", page.Message);
            await PresentationTests.Until(() => page.OtherPcsGate.IsBlocked);
            Assert.Contains("set to Public", page.OtherPcsGate.Problem);

            page.OtherPcsGate.LetIn.Execute(null);
            await PresentationTests.Until(() => !page.OtherPcsGate.IsBlocked);
            Assert.Equal(1, gate.Asked);
            Assert.Contains("lets other PCs on your network in", page.Message);

            page.OtherPcs = false;
            Assert.False(page.OtherPcsGate.IsBlocked);
            page.OnHidden();
        }
    }
}
