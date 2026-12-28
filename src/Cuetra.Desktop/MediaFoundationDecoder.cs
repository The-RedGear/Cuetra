using System.IO;
using System.Runtime.InteropServices;
using Cuetra.Core.Voice;

namespace Cuetra.Desktop;

/// <summary>
/// Decodes MP3 (and anything else Windows can read) to 16-bit PCM with Media Foundation, which ships
/// with Windows. Used for voice services that hand back MP3 links.
/// </summary>
public sealed class MediaFoundationDecoder : IAudioDecoder
{
    static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");      // MF_MT_MAJOR_TYPE
    static readonly Guid SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");        // MF_MT_SUBTYPE
    static readonly Guid AudioType = new("73647561-0000-0010-8000-00aa00389b71");     // MFMediaType_Audio
    static readonly Guid Pcm = new("00000001-0000-0010-8000-00aa00389b71");           // MFAudioFormat_PCM
    static readonly Guid Bits = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");          // MF_MT_AUDIO_BITS_PER_SAMPLE
    static readonly Guid Rate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");          // MF_MT_AUDIO_SAMPLES_PER_SECOND
    static readonly Guid Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");      // MF_MT_AUDIO_NUM_CHANNELS
    const int FirstAudioStream = unchecked((int)0xFFFFFFFD);
    const int EndOfStream = 2;   // MF_SOURCE_READERF_ENDOFSTREAM
    static readonly object Started = new();
    static bool _started;

    public SpeechAudio Decode(byte[] data)
    {
        lock (Started)
        {
            if (!_started) { Check(MFStartup(0x00020070, 0), "start Media Foundation"); _started = true; }
        }
        var stream = SHCreateMemStream(data, data.Length);
        if (stream == IntPtr.Zero) throw new InvalidOperationException("out of memory");
        IntPtr byteStream = IntPtr.Zero;
        IMFSourceReader? reader = null;
        try
        {
            Check(MFCreateMFByteStreamOnStream(stream, out byteStream), "read the audio");
            Check(MFCreateSourceReaderFromByteStream(byteStream, IntPtr.Zero, out reader), "open the audio");
            Check(MFCreateMediaType(out var want), "set up the audio");
            want.SetGUID(MajorType, AudioType);
            want.SetGUID(SubType, Pcm);
            want.SetUINT32(Bits, 16);
            Check(reader.SetCurrentMediaType(FirstAudioStream, IntPtr.Zero, want), "convert the audio");
            Marshal.ReleaseComObject(want);
            Check(reader.GetCurrentMediaType(FirstAudioStream, out var got), "convert the audio");
            got.GetUINT32(Rate, out var rate);
            got.GetUINT32(Channels, out var channels);
            Marshal.ReleaseComObject(got);
            using var pcm = new MemoryStream();
            while (true)
            {
                Check(reader.ReadSample(FirstAudioStream, 0, out _, out var flags, out _, out var sample), "decode the audio");
                if (sample is not null)
                {
                    try
                    {
                        Check(sample.ConvertToContiguousBuffer(out var buffer), "decode the audio");
                        try
                        {
                            Check(buffer.Lock(out var ptr, out _, out var length), "decode the audio");
                            var chunk = new byte[length];
                            Marshal.Copy(ptr, chunk, 0, length);
                            buffer.Unlock();
                            pcm.Write(chunk);
                        }
                        finally { Marshal.ReleaseComObject(buffer); }
                    }
                    finally { Marshal.ReleaseComObject(sample); }
                }
                if ((flags & EndOfStream) != 0) break;
                if (pcm.Length > 200_000_000) throw new InvalidOperationException("the audio is too long");
            }
            if (rate == 0 || channels == 0) throw new InvalidOperationException("the audio has no sound in it");
            return new SpeechAudio(pcm.ToArray(), (int)rate, (int)channels, 16);
        }
        finally
        {
            if (reader is not null) Marshal.ReleaseComObject(reader);
            if (byteStream != IntPtr.Zero) Marshal.Release(byteStream);
            Marshal.Release(stream);
        }
    }

    static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidOperationException($"Windows could not {what} (0x{hr:X8})");
    }

    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateMFByteStreamOnStream(IntPtr stream, out IntPtr byteStream);
    [DllImport("mfplat.dll", ExactSpelling = true)] static extern int MFCreateMediaType(out IMFMediaType type);
    [DllImport("mfreadwrite.dll", ExactSpelling = true)] static extern int MFCreateSourceReaderFromByteStream(IntPtr byteStream, IntPtr attributes, out IMFSourceReader reader);
    [DllImport("shlwapi.dll", ExactSpelling = true)] static extern IntPtr SHCreateMemStream(byte[] data, int size);

    // COM interfaces: methods are listed in vtable order. Slots Cuetra does not call are placeholders.

    [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReader
    {
        void GetStreamSelection(); void SetStreamSelection(); void GetNativeMediaType();
        [PreserveSig] int GetCurrentMediaType(int stream, out IMFMediaType type);
        [PreserveSig] int SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType type);
        void SetCurrentPosition();
        [PreserveSig] int ReadSample(int stream, int control, out int actualStream, out int flags, out long timestamp, out IMFSample? sample);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare();
        [PreserveSig] int GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, out uint value);
        void GetUINT64(); void GetDouble(); void GetGUID(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown(); void SetItem(); void DeleteItem(); void DeleteAllItems();
        [PreserveSig] int SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, uint value);
        void SetUINT64(); void SetDouble();
        [PreserveSig] int SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPStruct)] Guid value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        // IMFAttributes (30)
        void A1(); void A2(); void A3(); void A4(); void A5(); void A6(); void A7(); void A8(); void A9(); void A10();
        void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18(); void A19(); void A20();
        void A21(); void A22(); void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29(); void A30();
        void GetSampleFlags(); void SetSampleFlags(); void GetSampleTime(); void SetSampleTime(); void GetSampleDuration(); void SetSampleDuration();
        void GetBufferCount(); void GetBufferByIndex();
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
        [PreserveSig] int Unlock();
    }
}
