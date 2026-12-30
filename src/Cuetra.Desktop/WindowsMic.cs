using System.Runtime.InteropServices;
using System.Text;
using Cuetra.Core.PngTuber;

namespace Cuetra.Desktop;

/// <summary>
/// Listens to a mic with Windows' waveIn functions (winmm, no extra packages): 16-bit mono at
/// 16 kHz, in 20 ms blocks, read on its own thread. Windows gives device names up to 31
/// characters long, so a long name shows cut short.
/// </summary>
internal sealed class WindowsMic : IMicInput
{
    const uint WaveMapper = 0xFFFFFFFF;
    const uint CallbackEvent = 0x00050000;
    const uint Done = 0x00000001;

    public IReadOnlyList<string> Devices()
    {
        var names = new List<string>();
        var count = waveInGetNumDevs();
        for (uint i = 0; i < count; i++)
            if (waveInGetDevCapsW((UIntPtr)i, out var caps, (uint)Marshal.SizeOf<WaveInCaps>()) == 0) names.Add(caps.Name);
        return names;
    }

    public IDisposable Listen(string? device, Action<short[], int> heard)
    {
        var id = WaveMapper;
        if (!string.IsNullOrWhiteSpace(device))
        {
            var names = Devices();
            var at = names.ToList().FindIndex(n => string.Equals(n, device, StringComparison.OrdinalIgnoreCase));
            if (at < 0) at = names.ToList().FindIndex(n => device.StartsWith(n, StringComparison.OrdinalIgnoreCase) || n.StartsWith(device, StringComparison.OrdinalIgnoreCase));
            if (at < 0) throw new InvalidOperationException("Windows has no mic by that name now. It may be unplugged.");
            id = (uint)at;
        }
        return new Session(id, heard);
    }

    sealed class Session : IDisposable
    {
        const int Rate = 16000, Block = 320, Buffers = 4;
        static readonly int HeaderSize = Marshal.SizeOf<WaveHeader>();
        readonly AutoResetEvent _ready = new(false);
        readonly IntPtr[] _headers = new IntPtr[Buffers];
        readonly Action<short[], int> _heard;
        readonly Thread _thread;
        IntPtr _wave;
        volatile bool _stop;

        public Session(uint id, Action<short[], int> heard)
        {
            _heard = heard;
            var format = new WaveFormat { FormatTag = 1, Channels = 1, SamplesPerSec = Rate, AvgBytesPerSec = Rate * 2, BlockAlign = 2, BitsPerSample = 16 };
            Check(waveInOpen(out _wave, id, ref format, _ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent));
            try
            {
                for (var i = 0; i < Buffers; i++)
                {
                    var header = new WaveHeader { Data = Marshal.AllocHGlobal(Block * 2), BufferLength = Block * 2 };
                    _headers[i] = Marshal.AllocHGlobal(HeaderSize);
                    Marshal.StructureToPtr(header, _headers[i], false);
                    Check(waveInPrepareHeader(_wave, _headers[i], (uint)HeaderSize));
                    Check(waveInAddBuffer(_wave, _headers[i], (uint)HeaderSize));
                }
                Check(waveInStart(_wave));
            }
            catch
            {
                Close();
                throw;
            }
            _thread = new Thread(Read) { IsBackground = true, Name = "Cuetra mic" };
            _thread.Start();
        }

        void Read()
        {
            var samples = new short[Block];
            while (!_stop)
            {
                _ready.WaitOne(250);
                foreach (var h in _headers)
                {
                    if (_stop) return;
                    var header = Marshal.PtrToStructure<WaveHeader>(h);
                    if ((header.Flags & Done) == 0) continue;
                    var n = Math.Min(Block, (int)header.BytesRecorded / 2);
                    Marshal.Copy(header.Data, samples, 0, n);
                    try { _heard(samples, n); } catch { /* the listener reports its own problems */ }
                    waveInAddBuffer(_wave, h, (uint)HeaderSize);
                }
            }
        }

        public void Dispose()
        {
            if (_stop) return;
            _stop = true;
            _ready.Set();
            if (Thread.CurrentThread != _thread) _thread.Join(1000);
            Close();
        }

        void Close()
        {
            if (_wave != IntPtr.Zero)
            {
                waveInReset(_wave);
                foreach (var h in _headers.Where(h => h != IntPtr.Zero)) waveInUnprepareHeader(_wave, h, (uint)HeaderSize);
                waveInClose(_wave);
                _wave = IntPtr.Zero;
            }
            for (var i = 0; i < Buffers; i++)
            {
                if (_headers[i] == IntPtr.Zero) continue;
                Marshal.FreeHGlobal(Marshal.PtrToStructure<WaveHeader>(_headers[i]).Data);
                Marshal.FreeHGlobal(_headers[i]);
                _headers[i] = IntPtr.Zero;
            }
            _ready.Dispose();
        }

        static void Check(uint result)
        {
            if (result == 0) return;
            var text = new StringBuilder(256);
            waveInGetErrorTextW(result, text, (uint)text.Capacity);
            throw new InvalidOperationException(text.Length > 0 ? $"Windows said: {text.ToString().TrimEnd('.')}." : $"Windows said no (code {result}).");
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WaveInCaps
    {
        public ushort Mid, Pid;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name;
        public uint Formats;
        public ushort Channels, Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveFormat
    {
        public ushort FormatTag, Channels;
        public uint SamplesPerSec, AvgBytesPerSec;
        public ushort BlockAlign, BitsPerSample, Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHeader
    {
        public IntPtr Data;
        public uint BufferLength, BytesRecorded;
        public IntPtr User;
        public uint Flags, Loops;
        public IntPtr Next, Reserved;
    }

    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint waveInGetDevCapsW(UIntPtr id, out WaveInCaps caps, uint size);
    [DllImport("winmm.dll")] static extern uint waveInOpen(out IntPtr wave, uint id, ref WaveFormat format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern uint waveInPrepareHeader(IntPtr wave, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint waveInUnprepareHeader(IntPtr wave, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint waveInAddBuffer(IntPtr wave, IntPtr header, uint size);
    [DllImport("winmm.dll")] static extern uint waveInStart(IntPtr wave);
    [DllImport("winmm.dll")] static extern uint waveInReset(IntPtr wave);
    [DllImport("winmm.dll")] static extern uint waveInClose(IntPtr wave);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint waveInGetErrorTextW(uint error, StringBuilder text, uint size);
}
