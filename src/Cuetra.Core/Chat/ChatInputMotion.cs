namespace Cuetra.Core.Chat;

/// <summary>
/// How the message box moves, in the Chat window and the OBS dock. One style and one speed, set in
/// Chat settings, Message box. Each style reacts to three moments: clicking into the box (focus),
/// each key you type, and sending. Reduce motion in Settings, or Windows' animation effects off,
/// turns it all off in the Chat window whatever is picked here.
/// </summary>
public static class ChatInputMotion
{
    public const string Off = "off", Glow = "glow", Lift = "lift", Pulse = "pulse";
    public const string Slow = "slow", Normal = "normal", Fast = "fast";

    /// <summary>Every style, in the order Chat settings shows them.</summary>
    public static readonly string[] Styles = [Off, Glow, Lift, Pulse];
    public static readonly string[] Speeds = [Slow, Normal, Fast];

    /// <summary>A soft accent glow around the box while you type in it, brighter for a moment as you type and when you send.</summary>
    public static bool GlowsOnFocus(string style) => style == Glow;
    /// <summary>The box rises a little while you type in it.</summary>
    public static bool LiftsOnFocus(string style) => style == Lift;
    /// <summary>Each key gives the glow a small flicker.</summary>
    public static bool ReactsToTyping(string style) => style == Glow;
    /// <summary>Sending gives the box a little press (lift), a flash (glow) or an accent ring going out (pulse).</summary>
    public static bool ReactsToSend(string style) => style is Glow or Lift or Pulse;

    public static string NormalStyle(string? style) => Styles.Contains(style) ? style! : Glow;
    public static string NormalSpeed(string? speed) => Speeds.Contains(speed) ? speed! : Normal;

    /// <summary>How long each moment takes, in milliseconds, at a speed. Slow is about 1.6 times normal, fast about 0.6.</summary>
    public static Timing For(string? speed)
    {
        var f = NormalSpeed(speed) switch { Slow => 1.6, Fast => 0.6, _ => 1.0 };
        return new Timing((int)Math.Round(180 * f), (int)Math.Round(140 * f), (int)Math.Round(360 * f));
    }

    public readonly record struct Timing(int FocusMs, int TypeMs, int SendMs);
}
