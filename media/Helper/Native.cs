using System;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;

namespace Racha.Media;

// Solo los prefijos públicos utilizados de las estructuras AV* de FFmpeg 8.x, ABI de 64 bits.
// La memoria de estas estructuras siempre la reserva y libera la biblioteca, no el CLR.
internal static unsafe class Native
{
    internal const int Eof = -541478725;
    internal const int Again = -11;
    internal const int Video = 0, Audio = 1;
    internal const int Key = 1;
    internal const int SeekBack = 1;
    internal const int WriteOnly = 2;

    [StructLayout(LayoutKind.Sequential)] internal struct Rational
    {
        public int Num, Den;
        public readonly long Ticks(double sec) => checked((long)Math.Round(sec * Den / Num));
    }

    [StructLayout(LayoutKind.Sequential)] internal struct CodecParams
    {
        public int Type, Id;
        public uint CodecTag;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct AVStream
    {
        public nint Class;
        public int Index, Id;
        public CodecParams* Parameters;
        public nint PrivateData;
        public Rational TimeBase;
        public long StartTime, Duration, Frames;
        public int Disposition, Discard;
        public Rational Aspect;
        public nint Metadata;
        public Rational Rate;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Format
    {
        public nint Class, IFormat, OFormat, PrivateData, IO;
        public int Flags;
        public uint Count;
        public AVStream** Streams;
        public uint NumGroups;
        public nint Groups;
        public uint NumChapters;
        public nint Chapters, Url;
        public long StartTime, Duration;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Packet
    {
        public nint Buffer;
        public long Pts, Dts;
        public nint Data;
        public int Size, Index, Flags;
        public nint Side;
        public int SideCount;
        public long Duration, Position;
    }

    [StructLayout(LayoutKind.Sequential)] internal struct Frame
    {
        public fixed ulong Data[8];
        public fixed int Stride[8];
        public nint Extended;
        public int Width, Height, Samples, Format, PictureType;
        public Rational Aspect;
        public long Pts;
    }

    private const string Fmt = "avformat-62.dll";
    private const string Codec = "avcodec-62.dll";
    private const string Util = "avutil-60.dll";
    private const string Scale = "swscale-9.dll";
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadLibraryExW(string path, nint file, uint flags);
    [DllImport("kernel32.dll")] private static extern uint SetErrorMode(uint mode);

    internal static void Init()
    {
        SetErrorMode(0x0001 | 0x0002 | 0x8000);
        string root=Path.Combine(AppContext.BaseDirectory,"obs-studio","bin","64bit");
        if(!Directory.Exists(root))root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio", "bin", "64bit");
        NativeLibrary.SetDllImportResolver(typeof(Native).Assembly, (name, _, _) =>
        {
            if (name != Fmt && name != Codec && name != Util && name != Scale) return 0;
            nint dll = LoadLibraryExW(Path.Combine(root, name), 0, 0x100 | 0x800);
            if (dll == 0) throw new DllNotFoundException(name, new Win32Exception(Marshal.GetLastWin32Error()));
            return dll;
        });
        if (!Environment.Is64BitProcess || (avformat_version() >> 16) != 62 ||
            (avcodec_version() >> 16) != 62 || (avutil_version() >> 16) != 60 ||
            (swscale_version() >> 16) != 9) throw new DllNotFoundException();
        av_log_set_level(-8);
    }

    internal static void Check(int rc, string context)
    {
        if (rc >= 0) return;
        byte* message = stackalloc byte[256];
        av_strerror(rc, message, 256);
        throw new IOException(context + " (" + Marshal.PtrToStringUTF8((nint)message) + ").");
    }

    [DllImport(Util)] private static extern uint avutil_version();
    [DllImport(Util)] private static extern int av_strerror(int err, byte* buf, nuint len);
    [DllImport(Util)] private static extern void av_log_set_level(int level);
    [DllImport(Util)] internal static extern int av_dict_set(nint* dict, string key, string value, int flags);
    [DllImport(Util)] internal static extern void av_dict_free(nint* dict);
    [DllImport(Util)] internal static extern int av_opt_set_int(nint obj, string name, long value, int searchFlags);
    [DllImport(Util)] internal static extern Frame* av_frame_alloc();
    [DllImport(Util)] internal static extern void av_frame_free(Frame** frame);
    [DllImport(Util)] internal static extern void av_frame_unref(Frame* frame);
    [DllImport(Util)] internal static extern int av_get_pix_fmt(string name);
    [DllImport(Fmt)] private static extern uint avformat_version();
    [DllImport(Fmt)] internal static extern nint av_find_input_format(string name);
    [DllImport(Fmt)] internal static extern int avformat_open_input(Format** ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, nint type, nint* options);
    [DllImport(Fmt)] internal static extern int av_read_frame(Format* ctx, Packet* packet);
    [DllImport(Fmt)] internal static extern int av_seek_frame(Format* ctx, int index, long ts, int flags);
    [DllImport(Fmt)] internal static extern void avformat_close_input(Format** ctx);
    [DllImport(Fmt)] internal static extern int avformat_alloc_output_context2(Format** ctx, nint ofmt, string format, [MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport(Fmt)] internal static extern AVStream* avformat_new_stream(Format* ctx, nint codec);
    [DllImport(Fmt)] internal static extern int avio_open(nint* io, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);
    [DllImport(Fmt)] internal static extern int avio_closep(nint* io);
    [DllImport(Fmt)] internal static extern int avformat_write_header(Format* ctx, nint* options);
    [DllImport(Fmt)] internal static extern int av_interleaved_write_frame(Format* ctx, Packet* pkt);
    [DllImport(Fmt)] internal static extern int av_write_trailer(Format* ctx);
    [DllImport(Fmt)] internal static extern void avformat_free_context(Format* ctx);
    [DllImport(Codec)] private static extern uint avcodec_version();
    [DllImport(Codec)] internal static extern Packet* av_packet_alloc();
    [DllImport(Codec)] internal static extern void av_packet_free(Packet** pkt);
    [DllImport(Codec)] internal static extern void av_packet_unref(Packet* pkt);
    [DllImport(Codec)] internal static extern void av_packet_rescale_ts(Packet* pkt, Rational from, Rational to);
    [DllImport(Codec)] internal static extern int avcodec_parameters_copy(CodecParams* dest, CodecParams* src);
    [DllImport(Codec)] internal static extern nint avcodec_find_decoder(int id);
    [DllImport(Codec)] internal static extern nint avcodec_alloc_context3(nint decoder);
    [DllImport(Codec)] internal static extern int avcodec_parameters_to_context(nint ctx, CodecParams* parameters);
    [DllImport(Codec)] internal static extern int avcodec_open2(nint ctx, nint decoder, nint options);
    [DllImport(Codec)] internal static extern int avcodec_send_packet(nint ctx, Packet* packet);
    [DllImport(Codec)] internal static extern int avcodec_receive_frame(nint ctx, Frame* frame);
    [DllImport(Codec)] internal static extern void avcodec_flush_buffers(nint ctx);
    [DllImport(Codec)] internal static extern void avcodec_free_context(nint* ctx);
    [DllImport(Scale)] private static extern uint swscale_version();
    [DllImport(Scale)] internal static extern nint sws_getContext(int w, int h, int fmt, int width, int height, int format, int flags, nint srcF, nint dstF, nint param);
    [DllImport(Scale)] internal static extern int sws_scale(nint scaler, ulong* data, int* stride, int y, int h, byte** output, int* line);
    [DllImport(Scale)] internal static extern void sws_freeContext(nint scaler);
}
