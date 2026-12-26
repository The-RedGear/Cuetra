using System.Runtime.InteropServices;
using Cuetra.Core.Voice;

namespace Cuetra.Desktop;

/// <summary>
/// Plays speech on a chosen output device with Windows' waveOut functions (winmm, no extra
/// packages). Pause and resume pick up at the same spot. Windows gives device names up to 31
/// characters long, so a long name shows cut short.
/// </summary>
internal sealed class WaveOutput : IAudioOutput
{
    public IReadOnlyList<string> Devices()
    {
        var count = NativeMethods.waveOutGetNumDevs();
        var names = new List<string>();
        for (uint i = 0; i < count; i++)
        {
            var caps = new NativeMethods.WaveOutCaps();
            if (NativeMethods.waveOutGetDevCapsW((UIntPtr)i, ref caps, (uint)Marshal.SizeOf<NativeMethods.WaveOutCaps>()) == 0) names.Add(caps.Name);
        }
        return names;
    }

    public IPlayback Play(SpeechAudio audio, string? device, int volume)
    {
        var id = NativeMethods.WaveMapper;
        if (!string.IsNullOrWhiteSpace(device))
        {
            var index = Devices().ToList().FindIndex(n => string.Equals(n, device, StringComparison.OrdinalIgnoreCase));
            if (index < 0) throw new InvalidOperationException($"The output {device} is not plugged in or turned on. Pick another on Voice > Output.");
            id = (uint)index;
        }
        return new WavePlayback(audio, id, volume);
    }

    sealed class WavePlayback : IPlayback
    {
        readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        readonly IntPtr _handle;
        readonly IntPtr _header;
        readonly GCHandle _pin;
        readonly AutoResetEvent _signal = new(false);
        int _closed;

        public WavePlayback(SpeechAudio audio, uint device, int volume)
        {
            var pcm = Scale(audio, volume);
            var format = new NativeMethods.WaveFormat
            {
                FormatTag = 1, Channels = (ushort)audio.Channels, SamplesPerSec = (uint)audio.SampleRate,
                BitsPerSample = (ushort)audio.BitsPerSample, BlockAlign = (ushort)(audio.Channels * audio.BitsPerSample / 8),
            };
            format.AvgBytesPerSec = format.SamplesPerSec * format.BlockAlign;
            var r = NativeMethods.waveOutOpen(out _handle, (UIntPtr)device, ref format, _signal.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, NativeMethods.CallbackEvent);
            if (r != 0) throw new InvalidOperationException($"Windows could not open the audio output (error {r}). Check the device on Voice > Output.");
            _pin = GCHandle.Alloc(pcm, GCHandleType.Pinned);
            _header = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.WaveHeader>());
            Marshal.StructureToPtr(new NativeMethods.WaveHeader { Data = _pin.AddrOfPinnedObject(), BufferLength = (uint)pcm.Length }, _header, false);
            var size = (uint)Marshal.SizeOf<NativeMethods.WaveHeader>();
            if (NativeMethods.waveOutPrepareHeader(_handle, _header, size) != 0 || NativeMethods.waveOutWrite(_handle, _header, size) != 0)
            {
                Close();
                throw new InvalidOperationException("Windows could not play the audio on that output.");
            }
            new Thread(Watch) { IsBackground = true, Name = "Cuetra speech output" }.Start();
        }

        public Task Finished => _done.Task;
        public void Pause() { if (_closed == 0) NativeMethods.waveOutPause(_handle); }
        public void Resume() { if (_closed == 0) NativeMethods.waveOutRestart(_handle); }
        public void Stop() { if (_closed == 0) NativeMethods.waveOutReset(_handle); }

        void Watch()
        {
            const uint Done = 1;
            while (_closed == 0)
            {
                _signal.WaitOne(250);
                var flags = (uint)Marshal.ReadInt32(_header, (int)Marshal.OffsetOf<NativeMethods.WaveHeader>(nameof(NativeMethods.WaveHeader.Flags)));
                if ((flags & Done) != 0) break;
            }
            Close();
            _done.TrySetResult();
        }

        void Close()
        {
            if (Interlocked.Exchange(ref _closed, 1) == 1) return;
            NativeMethods.waveOutReset(_handle);
            NativeMethods.waveOutUnprepareHeader(_handle, _header, (uint)Marshal.SizeOf<NativeMethods.WaveHeader>());
            NativeMethods.waveOutClose(_handle);
            Marshal.FreeHGlobal(_header);
            if (_pin.IsAllocated) _pin.Free();
        }

        public void Dispose() { Stop(); }

        static byte[] Scale(SpeechAudio audio, int volume)
        {
            var copy = (byte[])audio.Pcm.Clone();
            if (volume >= 100 || audio.BitsPerSample != 16) return copy;
            var factor = Math.Clamp(volume, 0, 100) / 100.0;
            for (var i = 0; i + 1 < copy.Length; i += 2)
            {
                var s = (short)(copy[i] | (copy[i + 1] << 8));
                var v = (short)Math.Round(s * factor);
                copy[i] = (byte)v;
                copy[i + 1] = (byte)(v >> 8);
            }
            return copy;
        }
    }

    static class NativeMethods
    {
        public const uint WaveMapper = 0xFFFFFFFF;
        public const uint CallbackEvent = 0x00050000;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct WaveFormat
        {
            public ushort FormatTag, Channels;
            public uint SamplesPerSec, AvgBytesPerSec;
            public ushort BlockAlign, BitsPerSample, Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WaveHeader
        {
            public IntPtr Data;
            public uint BufferLength, BytesRecorded;
            public IntPtr User;
            public uint Flags, Loops;
            public IntPtr Next, Reserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct WaveOutCaps
        {
            public ushort Mid, Pid;
            public uint DriverVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
            public uint Formats;
            public ushort Channels, Reserved;
            public uint Support;
        }

        [DllImport("winmm.dll")] public static extern uint waveOutGetNumDevs();
        [DllImport("winmm.dll", CharSet = CharSet.Unicode)] public static extern int waveOutGetDevCapsW(UIntPtr id, ref WaveOutCaps caps, uint size);
        [DllImport("winmm.dll")] public static extern int waveOutOpen(out IntPtr handle, UIntPtr device, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] public static extern int waveOutPrepareHeader(IntPtr handle, IntPtr header, uint size);
        [DllImport("winmm.dll")] public static extern int waveOutUnprepareHeader(IntPtr handle, IntPtr header, uint size);
        [DllImport("winmm.dll")] public static extern int waveOutWrite(IntPtr handle, IntPtr header, uint size);
        [DllImport("winmm.dll")] public static extern int waveOutPause(IntPtr handle);
        [DllImport("winmm.dll")] public static extern int waveOutRestart(IntPtr handle);
        [DllImport("winmm.dll")] public static extern int waveOutReset(IntPtr handle);
        [DllImport("winmm.dll")] public static extern int waveOutClose(IntPtr handle);
    }
}
