// ABI x64, OBS Studio 32.2.2 (https://github.com/obsproject/obs-studio/tree/32.2.2).
// C bool = byte, Windows BOOL = int. Las cadenas de libobs usan UTF-8.
using System.Runtime.InteropServices;
using System.Numerics;

internal static class Obs
{
    const string Lib = "obs.dll", Wgc = "libobs-winrt.dll";
    [StructLayout(LayoutKind.Sequential)] internal struct Video
    {
        public nint GraphicsModule;
        public int Fps, Denominator, BaseWidth, BaseHeight, Width, Height;
        public int Format, Adapter;
        public byte GpuConversion;
        public int ColorSpace, Range, Scale;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Audio
    {
        public int Rate, Speakers;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct CallData
    {
        public nint Stack;
        public nuint Size, Capacity;
        public byte Fixed;
    }

    [DllImport(Lib)] internal static extern byte obs_startup(string locale, nint moduleConfigPath, nint store);
    [DllImport(Lib)] internal static extern void obs_shutdown();
    [DllImport(Lib)] internal static extern int obs_reset_video(ref Video info);
    [DllImport(Lib)] internal static extern void obs_set_video_levels(float white, float peak);
    [DllImport(Lib)] internal static extern byte obs_reset_audio(ref Audio info);
    [DllImport(Lib)] internal static extern nint obs_get_audio();
    [DllImport(Lib)] internal static extern nint obs_get_video();
    [DllImport(Lib)] internal static extern int obs_open_module(out nint module, [MarshalAs(UnmanagedType.LPUTF8Str)] string dll, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);
    [DllImport(Lib)] internal static extern byte obs_init_module(nint module);
    [DllImport(Lib)] internal static extern void obs_post_load_modules();
    [DllImport(Lib)] internal static extern nint obs_data_create_from_json([MarshalAs(UnmanagedType.LPUTF8Str)] string json);
    [DllImport(Lib)] internal static extern void obs_data_release(nint data);
    [DllImport(Lib)] internal static extern nint obs_source_create(string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint data, nint hotkeys);
    [DllImport(Lib)] internal static extern nint obs_source_create_private(string id, string name, nint data);
    [DllImport(Lib)] internal static extern void obs_source_filter_add(nint source, nint filter);
    [DllImport(Lib)] internal static extern uint obs_source_get_flags(nint source);
    [DllImport(Lib)] internal static extern void obs_source_set_flags(nint source, uint flags);
    [DllImport(Lib)] internal static extern void obs_source_set_volume(nint source, float multiplier);
    [DllImport(Lib)] internal static extern void obs_source_set_muted(nint source, byte muted);
    [DllImport(Lib)] internal static extern void obs_source_release(nint source);
    [DllImport(Lib)] internal static extern void obs_set_output_source(int channel, nint source);
    [DllImport(Lib)] internal static extern void obs_source_set_audio_mixers(nint source, int mixers);
    [DllImport(Lib)] internal static extern nint obs_video_encoder_create(string id, string name, nint data, nint hotkeys);
    [DllImport(Lib)] internal static extern nint obs_get_encoder_codec(string id);
    [DllImport(Lib)] internal static extern nint obs_audio_encoder_create(string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint data, nuint mixer, nint hotkeys);
    [DllImport(Lib)] internal static extern void obs_encoder_release(nint encoder);
    [DllImport(Lib)] internal static extern void obs_encoder_set_video(nint encoder, nint video);
    [DllImport(Lib)] internal static extern void obs_encoder_set_audio(nint encoder, nint audio);
    [DllImport(Lib)] internal static extern nint obs_encoder_get_last_error(nint encoder);
    [DllImport(Lib)] internal static extern byte obs_encoder_get_extra_data(nint encoder, out nint data, out nuint size);
    [DllImport(Lib)] internal static extern int obs_encoder_get_priming_samples(nint encoder);
    [DllImport(Lib)] internal static extern int obs_encoder_get_frame_size(nint encoder);
    [DllImport(Lib)] internal static extern long os_gettime_ns();
    // Prefijo estable de encoder_packet en x64. La memoria es prestada por libobs.
    [StructLayout(LayoutKind.Sequential)] internal struct Encoded
    {
        public nint Data;
        public nuint Size;
        public long Pts, Dts;
        public int Numerator, Denominator, Type;
        public byte Key;
        public long DtsUsec, SystemUsec;
        public int Priority, DropPriority;
        public nuint TrackIndex;
    }
    internal delegate void PacketCallback(nint output, in Encoded packet, nint timing, nint param);
    [DllImport(Lib)] internal static extern void obs_output_add_packet_callback(nint output, PacketCallback callback, nint param);
    [DllImport(Lib)] internal static extern void obs_output_remove_packet_callback(nint output, PacketCallback callback, nint param);
    [DllImport(Lib)] internal static extern nint obs_output_create(string id, string name, nint data, nint hotkeys);
    [DllImport(Lib)] internal static extern void obs_output_release(nint output);
    [DllImport(Lib)] internal static extern void obs_output_update(nint output, nint data);
    [DllImport(Lib)] internal static extern void obs_output_set_video_encoder(nint output, nint encoder);
    [DllImport(Lib)] internal static extern void obs_output_set_audio_encoder(nint output, nint encoder, nuint index);
    [DllImport(Lib)] internal static extern byte obs_output_start(nint output);
    [DllImport(Lib)] internal static extern byte obs_output_pause(nint output, byte pause);
    [DllImport(Lib)] internal static extern byte obs_output_active(nint output);
    [DllImport(Lib)] internal static extern void obs_output_stop(nint output);
    [DllImport(Lib)] internal static extern void obs_output_force_stop(nint output);
    [DllImport(Lib)] internal static extern nint obs_output_get_last_error(nint output);
    [DllImport(Lib)] internal static extern nint obs_output_get_signal_handler(nint output);
    [DllImport(Lib)] internal static extern nint obs_output_get_proc_handler(nint output);
    [DllImport(Lib)] internal static extern byte proc_handler_call(nint handler, string name, ref CallData data);
    [DllImport(Lib)] internal static extern byte calldata_get_string(ref CallData data, string name, out nint result);
    [DllImport(Lib)] internal static extern void bfree(nint memory);
    internal delegate void SignalCallback(nint param, nint data);
    [DllImport(Lib)] internal static extern void signal_handler_connect(nint handler, string signal, SignalCallback callback, nint param);
    [DllImport(Lib)] internal static extern void signal_handler_disconnect(nint handler, string signal, SignalCallback callback, nint param);
    [DllImport(Lib)] internal static extern nint ms_find_window_top_level(int mode, int priority, [MarshalAs(UnmanagedType.LPUTF8Str)] string windowClass, [MarshalAs(UnmanagedType.LPUTF8Str)] string title, [MarshalAs(UnmanagedType.LPUTF8Str)] string exe);

    internal delegate void DrawCallback(nint param, int width, int height);
    internal delegate void GraphicsTask(nint param);
    [DllImport(Lib)] internal static extern void obs_add_main_render_callback(DrawCallback draw, nint param);
    [DllImport(Lib)] internal static extern void obs_remove_main_render_callback(DrawCallback draw, nint param);
    [DllImport(Lib)] internal static extern void obs_queue_task(int type, GraphicsTask task, nint param, byte wait);
    [DllImport(Lib)] internal static extern void gs_clear(int flags, in Vector4 color, float depth, byte stencil);
    [DllImport(Lib)] internal static extern nint gs_texture_create(int w, int h, int format, int levels, ref nint pixels, int flags);
    [DllImport(Lib)] internal static extern void gs_texture_destroy(nint texture);
    [DllImport(Lib)] internal static extern void obs_enter_graphics();
    [DllImport(Lib)] internal static extern void obs_leave_graphics();
    [DllImport(Lib)] internal static extern void gs_matrix_push();
    [DllImport(Lib)] internal static extern void gs_matrix_pop();
    [DllImport(Lib)] internal static extern void gs_matrix_scale3f(float x, float y, float z);
    [DllImport(Lib)] internal static extern void gs_matrix_translate3f(float x, float y, float z);
    [DllImport(Lib)] internal static extern int gs_duplicator_get_monitor_index(nint monitor);
    [StructLayout(LayoutKind.Sequential)] internal struct MonitorInfo
    {
        public int Rotation, X, Y, Width, Height;
    }
    [DllImport(Lib)] internal static extern byte gs_get_duplicator_monitor_info(int index, out MonitorInfo info);
    [DllImport(Lib)] internal static extern nint gs_duplicator_create(int index);
    [DllImport(Lib)] internal static extern void gs_duplicator_destroy(nint duplicator);
    [DllImport(Lib)] internal static extern byte gs_duplicator_update_frame(nint duplicator);
    [DllImport(Lib)] internal static extern nint gs_duplicator_get_texture(nint duplicator);
    [DllImport(Lib)] internal static extern int gs_duplicator_get_color_space(nint duplicator);
    [DllImport(Lib)] internal static extern int gs_texture_get_width(nint texture);
    [DllImport(Lib)] internal static extern int gs_texture_get_height(nint texture);
    [DllImport(Lib)] internal static extern int gs_texture_get_color_format(nint texture);
    [DllImport(Lib)] internal static extern nint gs_get_render_target();
    [DllImport(Lib)] internal static extern void gs_copy_texture(nint destination, nint source);
    [DllImport(Lib)] internal static extern nint obs_get_base_effect(int effect);
    [DllImport(Lib)] internal static extern nint gs_effect_get_param_by_name(nint effect, string name);
    [DllImport(Lib)] internal static extern void gs_effect_set_texture_srgb(nint param, nint texture);
    [DllImport(Lib)] internal static extern byte gs_effect_loop(nint effect, nint technique);
    [DllImport(Lib)] internal static extern void gs_draw_sprite(nint texture, int flags, int width, int height);
    [DllImport(Lib)] internal static extern byte gs_framebuffer_srgb_enabled();
    [DllImport(Lib)] internal static extern void gs_enable_framebuffer_srgb(byte enable);
    [DllImport(Lib)] internal static extern void gs_enable_blending(byte enable);
    [DllImport(Wgc)] internal static extern nint winrt_capture_init_window(int cursor, nint window, int clientArea, int forceSdr);
    [DllImport(Wgc)] internal static extern nint winrt_capture_init_monitor(int cursor, nint monitor, int forceSdr);
    [DllImport(Wgc)] internal static extern int winrt_capture_active(nint capture);
    [DllImport(Wgc)] internal static extern int winrt_capture_width(nint capture);
    [DllImport(Wgc)] internal static extern int winrt_capture_height(nint capture);
    [DllImport(Wgc)] internal static extern void winrt_capture_render(nint capture);
    [DllImport(Wgc)] internal static extern void winrt_capture_free(nint capture);
}
