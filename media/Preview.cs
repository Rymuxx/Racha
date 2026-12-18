using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Racha;

// Media Foundation de Windows. El reproductor de Windows dibuja directamente en un HWND hijo.
public sealed class Preview : HwndHost
{
    private nint hwnd;
    private IMediaEngine? player;
    private Callback? callback;
    private Uri? source;
    private bool loaded, playing, muted, started;
    private double volume = 0.65;
    private TimeSpan requested;
    public event EventHandler? Opened;
    public event EventHandler? Ended;
    public event EventHandler? Click;
    public event Action<string>? Failed;
    public Duration NaturalDuration { get; private set; } = Duration.Automatic;

    public void Open(string path)
    {
        Close();
        source = new Uri(Path.GetFullPath(path));
        if (hwnd != 0) OpenSource();
    }

    public double Volume
    {
        get => volume;
        set { volume = Math.Clamp(value, 0, 1); player?.SetVolume(volume); }
    }

    public bool IsMuted
    {
        get => muted;
        set { muted = value; player?.SetMuted(muted ? 1 : 0); }
    }

    public TimeSpan Position
    {
        get
        {
            if (!loaded || player == null) return requested;
            double sec = player.GetCurrentTime();
            return double.IsFinite(sec) && sec >= 0 ? TimeSpan.FromSeconds(sec) : requested;
        }
        set
        {
            requested = value < TimeSpan.Zero ? TimeSpan.Zero : value;
            if (loaded) Seek();
        }
    }

    public void Play()
    {
        playing = true;
        if (loaded) player?.Play();
    }

    public void Pause()
    {
        playing = false;
        if (loaded) player?.Pause();
    }

    public void Stop() { Pause(); Position = TimeSpan.Zero; }

    public void Close()
    {
        callback = null;
        source = null;
        requested = TimeSpan.Zero;
        NaturalDuration = Duration.Automatic;
        playing = loaded = false;
        var old = player;
        player = null;
        if (old != null)
        {
            old.Shutdown();
            Marshal.ReleaseComObject(old);
        }
        if (started) { MFShutdown(); started = false; }
        if (hwnd != 0) InvalidateRect(hwnd, 0, true);
    }

    private void Seek()
    {
        long ticks = requested.Ticks;
        if (NaturalDuration.HasTimeSpan)
            ticks = Math.Min(ticks, Math.Max(0, NaturalDuration.TimeSpan.Ticks - 1));
        player?.SetCurrentTime(TimeSpan.FromTicks(ticks).TotalSeconds);
    }

    private void OpenSource()
    {
        IFactory? factory = null;
        IAttributes? attributes = null;
        try
        {
            if (source == null || !source.IsAbsoluteUri || !source.IsFile || !File.Exists(source.LocalPath))
                throw new IOException("No se encuentra el archivo de vídeo local.");
            Marshal.ThrowExceptionForHR(MFStartup(0x00020070, 0));
            started = true;
            callback = new Callback(this);
            Guid clsid = new("b44392da-499b-446b-a4cb-005fead0e6d5");
            Guid cb = new("c60381b8-83a4-41f8-a3d0-de05076849a9");
            Guid target = new("d988879b-67c9-4d92-baa7-6eadd446039d");
            factory = (IFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid, true)!)!;
            Marshal.ThrowExceptionForHR(MFCreateAttributes(out attributes, 2));
            attributes.SetUnknown(in cb, callback);
            attributes.SetUInt64(in target, (ulong)hwnd);
            factory.CreateInstance(0, attributes, out var raw);
            player = (IMediaEngine)raw;
            player.SetPreload(4);
            player.SetMuted(muted ? 1 : 0);
            player.SetVolume(volume);
            Marshal.ThrowExceptionForHR(player.SetSource(source.LocalPath));

        }
        catch (Exception ex) { Fail(ex); }
        finally
        {
            if (attributes != null) Marshal.ReleaseComObject(attributes);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    private void Fail(Exception ex)
    {
        Close();
        Failed?.Invoke(ex.Message);
    }

    private void HandleEvent(Callback sender, int kind, int hr)
    {
        if (sender != callback || player == null) return;

        if (kind == 5)
        {
            Fail(Marshal.GetExceptionForHR(hr) ?? new IOException("El reproductor no pudo abrir el clip."));
            return;
        }
        switch (kind)
        {
            case 10:   // LOADEDMETADATA
            case 1000: // FORMATCHANGE
                ResizeVideo();
                break;
            case 14 when !loaded: // CANPLAY
                var seconds = player.GetDuration();
                if (player.HasVideo() == 0) { Fail(new IOException("Windows no dispone de un decodificador para este vídeo.")); return; }
                if (double.IsFinite(seconds) && seconds > 0) NaturalDuration = new Duration(TimeSpan.FromSeconds(seconds));
                loaded = true;
                ResizeVideo();
                if (requested > TimeSpan.Zero) Seek();
                if (playing) player.Play();
                Opened?.Invoke(this, EventArgs.Empty);
                break;
            case 19: // ENDED
                player.Pause();
                playing = false;
                Ended?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void ResizeVideo()
    {
        if (player == null || hwnd == 0 || !GetClientRect(hwnd, out RectI rect)) return;
        int w = rect.Right, h = rect.Bottom;
        if (w <= 1 || h <= 1) return;
        if (player.GetVideoAspectRatio(out int x, out int y) == 0 && x > 0 && y > 0)
        {
            double ratio = (double)x / y;
            if (w > h * ratio) { rect.Left = (int)((w - h * ratio) / 2); rect.Right -= rect.Left; }
            else { rect.Top = (int)((h - w / ratio) / 2); rect.Bottom -= rect.Top; }
        }
        uint color = 0xff000000;
        player.UpdateVideoStream(0, in rect, in color);
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        const int flags = 0x40000000 | 0x10000000 | 0x04000000 | 0x0100 | 4;
        hwnd = CreateWindowExW(0, "STATIC", "", flags, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (hwnd == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        if (source != null) OpenSource();
        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef child)
    {
        Close();
        DestroyWindow(child.Handle);
        hwnd = 0;
    }

    protected override nint WndProc(nint window, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == 5 && player != null) ResizeVideo();
        if (msg == 0x0201)
        {
            Click?.Invoke(this, EventArgs.Empty);
            handled = true;
            return 0;
        }
        if (msg == 15 && player != null && loaded)
        {
            ValidateRect(window, 0);
            ResizeVideo();
            handled = true;
            return 0;
        }
        return base.WndProc(window, msg, wParam, lParam, ref handled);
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Callback(Preview owner) : INotify
    {
        public int EventNotify(int kind, nint first, int hresult)
        {
            if (!owner.Dispatcher.HasShutdownStarted && kind is 5 or 10 or 14 or 19 or 1000)
                owner.Dispatcher.BeginInvoke(new Action(() => owner.HandleEvent(this, kind, hresult)));
            return 0;
        }
    }

    [ComVisible(true), Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface INotify { [PreserveSig] int EventNotify(int kind, nint first, int hresult); }

    [StructLayout(LayoutKind.Sequential)] private struct RectI { public int Left,Top,Right,Bottom; }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAttributes
    {
        void GetItem(); void GetItemType(); void CompareItem(); void Compare(); void GetUInt32(); void GetUInt64();
        void GetDouble(); void GetGuid(); void GetStringLength(); void GetString(); void GetAllocatedString();
        void GetBlobSize(); void GetBlob(); void GetAllocatedBlob(); void GetUnknown();
        void SetItem(); void DeleteItem(); void DeleteAllItems(); void SetUInt32();
        void SetUInt64(in Guid key, ulong value);
        void SetDouble(); void SetGuid(); void SetString(); void SetBlob();
        void SetUnknown(in Guid key, [MarshalAs(UnmanagedType.IUnknown)] object obj);
    }

    [ComImport, Guid("4d645ace-26aa-4688-9be1-df3516990b93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFactory
    {
        void CreateInstance(int flags, IAttributes attrs, [MarshalAs(UnmanagedType.IUnknown)] out object player);
    }

    [ComImport, Guid("83015ead-b1e6-40d0-a98a-37145ffe1ad1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMediaEngine
    {
        void GetError(); void SetErrorCode(); void SetSourceElements();
        [PreserveSig] int SetSource([MarshalAs(UnmanagedType.BStr)] string url);
        void GetCurrentSource(); void GetNetworkState(); void GetPreload();
        [PreserveSig] int SetPreload(int mode);
        void GetBuffered();
        [PreserveSig] int Load();
        void CanPlayType(); void GetReadyState(); void IsSeeking();
        [PreserveSig] double GetCurrentTime();
        [PreserveSig] int SetCurrentTime(double seconds);
        void GetStartTime();
        [PreserveSig] double GetDuration();
        void IsPaused(); void GetDefaultPlaybackRate(); void SetDefaultPlaybackRate(); void GetPlaybackRate(); void SetPlaybackRate();
        void GetPlayed(); void GetSeekable(); void IsEnded(); void GetAutoPlay(); void SetAutoPlay(); void GetLoop(); void SetLoop();
        [PreserveSig] int Play();
        [PreserveSig] int Pause();
        void GetMuted();
        [PreserveSig] int SetMuted(int muted);
        void GetVolume();
        [PreserveSig] int SetVolume(double volume);
        [PreserveSig] int HasVideo();
        [PreserveSig] int HasAudio();
        [PreserveSig] int GetNativeVideoSize(out int w, out int h);
        [PreserveSig] int GetVideoAspectRatio(out int width, out int height);
        [PreserveSig] int Shutdown();
        void TransferVideoFrame(); void OnVideoStreamTick();
        void SetSourceFromByteStream(); void GetStatistics();
        [PreserveSig] int UpdateVideoStream(nint src, in RectI dest, in uint border);
    }

    [DllImport("mfplat.dll")] private static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IAttributes attributes, uint count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32.dll")] private static extern bool ValidateRect(nint hwnd, nint rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out RectI rect);
}




