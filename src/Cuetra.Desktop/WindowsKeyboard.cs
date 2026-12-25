using System.Runtime.InteropServices;
using Cuetra.Core.Recipes;
using Cuetra.Core.Recipes.Steps;

namespace Cuetra.Desktop;

/// <summary>Press keys for the desktop app: Windows SendInput, one key at a time, into the window in front.</summary>
internal static class WindowsKeyboard
{
    const uint InputKeyboard = 1, KeyUp = 0x2, Extended = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput { public int Dx, Dy; public uint MouseData, Flags, Time; public nint ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    struct KeyboardInput { public ushort Vk, Scan; public uint Flags, Time; public nint ExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyboardInput Keyboard; }
    [StructLayout(LayoutKind.Sequential)]
    struct Input { public uint Type; public InputUnion U; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, Input[] inputs, int size);

    // Keys Windows needs marked as extended, or they arrive as their number pad twins.
    static readonly HashSet<int> ExtendedKeys = [0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x2C, 0x6F, 0x5B, 0x90, 0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3];

    static void Send(int vk, bool up)
    {
        var flags = (up ? KeyUp : 0) | (ExtendedKeys.Contains(vk) ? Extended : 0);
        var input = new[] { new Input { Type = InputKeyboard, U = new InputUnion { Keyboard = new KeyboardInput { Vk = (ushort)vk, Flags = flags } } } };
        if (SendInput(1, input, Marshal.SizeOf<Input>()) != 1)
            throw new StepException("Windows did not accept the key press. If the window in front runs as administrator, run Cuetra as administrator too, or press keys into another window.");
    }

    public static async Task PressAsync(IReadOnlyList<KeyChord> chords, TimeSpan hold, TimeSpan gap, CancellationToken ct)
    {
        for (var i = 0; i < chords.Count; i++)
        {
            if (i > 0 && gap > TimeSpan.Zero) await Task.Delay(gap, ct);
            var chord = chords[i];
            var down = new List<int>();
            try
            {
                foreach (var m in chord.Modifiers) { Send(m, false); down.Add(m); }
                Send(chord.VirtualKey, false);
                down.Add(chord.VirtualKey);
                if (hold > TimeSpan.Zero) await Task.Delay(hold, CancellationToken.None);
            }
            finally
            {
                // Always let go, even after an error, so no key stays held down.
                for (var k = down.Count - 1; k >= 0; k--)
                    try { Send(down[k], true); } catch (StepException) { }
            }
        }
    }
}
