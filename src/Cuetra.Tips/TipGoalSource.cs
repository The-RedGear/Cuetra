using System.Globalization;
using Cuetra.Core.Events;
using Cuetra.Core.Goals;

namespace Cuetra.Tips;

/// <summary>
/// One tip service's tips, as something goals count. The connection publishes each tip once, however often the
/// service sends it, so every event here is a tip of its own.
/// </summary>
sealed class TipGoalSource(TipConnection service) : IGoalSource
{
    public string Platform => service.Source;
    public string Name => service.Name;
    public GoalKind Kind => GoalKind.Tips;

    public GoalSourceStatus New => service.State switch
    {
        TipState.Connected => GoalSourceStatus.Works("Tips count while Cuetra is connected. Ones sent while it is closed do not."),
        TipState.Connecting => GoalSourceStatus.Needs($"Connecting to {service.Name}."),
        TipState.Problem => GoalSourceStatus.Needs($"{service.Name} has a problem connecting. See Connections > {service.PageName}."),
        _ => GoalSourceStatus.Needs($"{service.Name} is not connected. Connect it on Connections > {service.PageName}."),
    };

    public GoalSourceStatus Total => GoalSourceStatus.Never("There is no tips total to read.");

    public GoalGain? Read(ShowEvent ev)
    {
        if (!TipEvents.Is(ev.Source, ev.Type) || !ev.Source.Equals(service.Source, StringComparison.OrdinalIgnoreCase)) return null;
        var own = service.Source == TipEvents.StreamElements ? "tip" : "donation";
        // A live tip brings a decimal. Simulate can bring what someone typed.
        var amount = Text(ev, own + "Amount");
        if (!decimal.TryParse(amount, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var n))
            throw new FormatException($"\"{amount}\" is not an amount of money. Write it like 12.50.");
        return new GoalGain(n) { Currency = Text(ev, own + "Currency").Trim(), Test = Text(ev, "isTest").Equals("true", StringComparison.OrdinalIgnoreCase) };
    }

    public Task<GoalTotal> ReadTotalAsync(CancellationToken ct) => throw new InvalidOperationException(Total.Text);

    static string Text(ShowEvent ev, string key) => Convert.ToString(ev.Data.GetValueOrDefault(key), CultureInfo.InvariantCulture) ?? "";
}
