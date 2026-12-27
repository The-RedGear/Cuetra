using System.Globalization;
using Cuetra.Core.Tools;

namespace Cuetra.Core.Recipes.Steps;

/// <summary>Streamer.bot's MIDI sub-actions: Note On, Control Change and Generic Event, to a MIDI output on Connections > MIDI.</summary>
internal sealed class MidiSteps(StepInfo info, MidiService? midi) : IStepHandler
{
    const string Where = "Its name on Connections > MIDI, under MIDI Out.";

    public static readonly StepInfo[] Definitions =
    [
        new("midi.note-on", "MIDI", "MIDI Note On", "Plays a note on a MIDI output, like lighting a pad. Sends Note Off after the duration when you want.", [
            new("device", "MIDI output", ArgKind.Text, true, Where),
            new("channel", "Channel", ArgKind.Number, Default: "1", Help: "1 to 16."),
            new("note", "Note", ArgKind.Number, true, "0 to 127. 60 is middle C."),
            new("velocity", "Velocity", ArgKind.Number, Default: "127", Help: "0 to 127."),
            new("duration", "Duration (ms)", ArgKind.Number, Default: "0", Help: "How long before Note Off. 0 sends no Note Off."),
            new("noteOff", "Send Note Off", ArgKind.Bool, Default: "true")]),
        new("midi.control-change", "MIDI", "MIDI Control Change", "Sends a Control Change to a MIDI output, like moving a fader.", [
            new("device", "MIDI output", ArgKind.Text, true, Where),
            new("channel", "Channel", ArgKind.Number, Default: "1", Help: "1 to 16."),
            new("controller", "Controller", ArgKind.Number, true, "0 to 127."),
            new("value", "Value", ArgKind.Number, true, "0 to 127.")]),
        new("midi.send", "MIDI", "MIDI Generic Event", "Sends any short MIDI message to a MIDI output.", [
            new("device", "MIDI output", ArgKind.Text, true, Where),
            new("command", "Command", ArgKind.Choice, Default: "NoteOn", Choices: ["NoteOn", "NoteOff", "ControlChange", "PatchChange", "ChannelAfterTouch", "PitchWheelChange"]),
            new("channel", "Channel", ArgKind.Number, Default: "1", Help: "1 to 16."),
            new("data1", "Data 1", ArgKind.Number, Default: "0", Help: "0 to 127: the note, controller or program."),
            new("data2", "Data 2", ArgKind.Number, Default: "0", Help: "0 to 127: the velocity or value.")]),
    ];

    public string Kind => info.Kind;
    public string Summary => info.Title;

    public IEnumerable<string> Validate(Step step)
    {
        if (string.IsNullOrWhiteSpace(step.Arg("device"))) yield return "say which MIDI output, by its name on Connections > MIDI.";
    }

    int Number(RunContext ctx, Step step, string key, int fallback, int min, int max, string label)
    {
        var text = (ctx.OptionalArg(step, key) ?? "").Trim();
        if (text.Length == 0) return fallback;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < min || n > max)
            throw new StepException($"{info.Title}: {label} is \"{text}\". Use a number from {min} to {max}.");
        return n;
    }

    public async Task<StepOutcome> ExecuteAsync(Step step, RunContext ctx)
    {
        var m = midi ?? throw new StepException($"{info.Title}: MIDI is not available here.");
        var device = (ctx.OptionalArg(step, "device") ?? "").Trim();
        var channel = Number(ctx, step, "channel", 1, 1, 16, "Channel");
        int command, d1, d2;
        switch (Kind)
        {
            case "midi.note-on":
                command = 0x90;
                d1 = Number(ctx, step, "note", -1, 0, 127, "Note");
                if (d1 < 0) throw new StepException($"{info.Title}: say which note, 0 to 127.");
                d2 = Number(ctx, step, "velocity", 127, 0, 127, "Velocity");
                break;
            case "midi.control-change":
                command = 0xB0;
                d1 = Number(ctx, step, "controller", -1, 0, 127, "Controller");
                d2 = Number(ctx, step, "value", -1, 0, 127, "Value");
                if (d1 < 0 || d2 < 0) throw new StepException($"{info.Title}: say which controller and value, 0 to 127.");
                break;
            default:
                var name = ctx.OptionalArg(step, "command") ?? "NoteOn";
                command = MidiService.CommandByte(name) ?? throw new StepException($"{info.Title}: Command is \"{name}\". Use NoteOn, NoteOff, ControlChange, PatchChange, ChannelAfterTouch or PitchWheelChange.");
                d1 = Number(ctx, step, "data1", 0, 0, 127, "Data 1");
                d2 = Number(ctx, step, "data2", 0, 0, 127, "Data 2");
                break;
        }
        if (ctx.Simulated)
        {
            ToolSteps.Say(ctx, $"Would send {MidiService.CommandName(command)} {d1} {d2} on channel {channel} to {device} (simulated: nothing sent).");
            return StepOutcome.Continue;
        }
        try
        {
            m.Send(device, command, channel, d1, d2);
            if (Kind == "midi.note-on")
            {
                var duration = Number(ctx, step, "duration", 0, 0, 600_000, "Duration");
                var off = !string.Equals((ctx.OptionalArg(step, "noteOff") ?? "true").Trim(), "false", StringComparison.OrdinalIgnoreCase);
                if (duration > 0 && off)
                {
                    await Task.Delay(duration, ctx.CancellationToken).ConfigureAwait(false);
                    m.Send(device, 0x80, channel, d1, 0);
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { throw new StepException($"{info.Title}: {ex.Message}"); }
        return StepOutcome.Continue;
    }
}
