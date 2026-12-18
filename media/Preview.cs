using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using WpfMedia = System.Windows.Media;

namespace Racha;

// WPF pinta las bandas negras. Media Foundation solo recibe la superficie que ocupa
// la imagen, con origen (0, 0), incluso si cambia de monitor durante la reproducción.
public sealed class Preview : System.Windows.Controls.Decorator, IDisposable
{
    private readonly VideoSurface surface;
    private double pictureRatio = 16.0 / 9;
    private nint hwnd;
    private IMediaEngine? player;
    private int[] audioStreams = [];
    public int AudioCount => audioStreams.Length;
    private Callback? callback;
    private Uri? source;
    private bool loaded, playing, muted, started, priming;
    private readonly System.Windows.Threading.DispatcherTimer primeLimit = new() { Interval = TimeSpan.FromSeconds(2) };
    private double volume = 0.65;
    private TimeSpan requested;
    public event EventHandler? Opened;
    public event EventHandler? Ended;
    public event EventHandler? Click;
    public event Action<string>? Failed;
    public Duration NaturalDuration { get; private set; } = Duration.Automatic;
    public nint Handle => hwnd;

    // La vista rápida deja los clics y el puntero al botón WPF que la contiene.
    internal bool PassPointer {get;init;}
    public void Dispose()
    {
        Close();
        surface.Dispose();
    }

    public Preview()
    {
        primeLimit.Tick += (_, _) =>
        {
            primeLimit.Stop();
            if (!priming || player == null) return;
            player.Pause();
            FinishOpening();
        };
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        surface = new VideoSurface(this);
        Child = surface;
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) return;
            InvalidateArrange();
            if (hwnd != 0) InvalidateRect(hwnd, 0, true);
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource != this) return;
            e.Handled = true;
            Click?.Invoke(this, EventArgs.Empty);
        };
    }

    protected override void OnRender(WpfMedia.DrawingContext context)
    {
        context.DrawRectangle(WpfMedia.Brushes.Black, null, new Rect(RenderSize));
    }

    protected override Size ArrangeOverride(Size available)
    {
        // El HWND se coloca con píxeles físicos enteros. Al redondear una sola vez
        // se evita una banda adicional en escalas fraccionarias (125 %, 150 %, etc.).
        var dpi = WpfMedia.VisualTreeHelper.GetDpi(this);
        double width = Math.Round(available.Width * dpi.DpiScaleX);
        double height = Math.Round(available.Height * dpi.DpiScaleY);
        double w = Math.Min(width, Math.Round(height * pictureRatio));
        double h = Math.Min(height, Math.Round(width / pictureRatio));
        double x = Math.Floor((width - w) / 2);
        double y = Math.Floor((height - h) / 2);
        surface.Arrange(new Rect(x / dpi.DpiScaleX, y / dpi.DpiScaleY, w / dpi.DpiScaleX, h / dpi.DpiScaleY));
        return available;
    }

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
        set { muted = value; player?.SetMuted(muted || priming ? 1 : 0); }
    }

    // Los índices de Media Foundation incluyen el vídeo y cualquier otro flujo.
    // Conservar solo los índices de audio, en su orden original en el archivo.
    private static int[] ReadAudioStreams(IMediaEngine media)
    {
        Guid major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"); // MF_MT_MAJOR_TYPE
        Guid audio = new("73647561-0000-0010-8000-00aa00389b71"); // MFMediaType_Audio
        if (media.GetNumberOfStreams(out int count) < 0 || count is < 1 or > 128) return [];
        var result = new System.Collections.Generic.List<int>();
        for (int i = 0; i < count; i++)
        {
            if (media.GetStreamAttribute(i, in major, out var item) < 0) continue;
            try
            {
                if (item.Kind == 72 && item.Pointer != 0 && Marshal.PtrToStructure<Guid>(item.Pointer) == audio)
                    result.Add(i);
            }
            finally { PropVariantClear(ref item); }
        }
        return result.ToArray();
    }

    // La selección pertenece exclusivamente al reproductor. No altera el MP4 ni el recorte.
    public bool SelectAudio(int index)
    {
        var media = player;
        if (!loaded || priming || media == null || (uint)index >= (uint)audioStreams.Length) return false;
        var previous = new int[audioStreams.Length];
        bool unchanged = true;
        for (int i = 0; i < audioStreams.Length; i++)
        {
            if (media.GetStreamSelection(audioStreams[i], out previous[i]) < 0) return false;
            if ((previous[i] != 0) != (i == index)) unchanged = false;
        }
        if (unchanged) return true;
        double resume = media.GetCurrentTime();
        bool ok = true;
        for (int i = 0; i < audioStreams.Length; i++)
            if (i != index && previous[i] != 0 && media.SetStreamSelection(audioStreams[i], 0) < 0) ok = false;
        if (ok && media.SetStreamSelection(audioStreams[index], 1) >= 0 && media.ApplyStreamSelections() >= 0)
        {
            if (resume > 0 && double.IsFinite(resume)) media.SetCurrentTime(resume);
            return true;
        }
        for (int i = 0; i < audioStreams.Length; i++)
            media.SetStreamSelection(audioStreams[i], previous[i]);
        media.ApplyStreamSelections();
        return false;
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
            if (loaded && !priming) Seek();
        }
    }

    public void Play()
    {
        playing = true;
        if (loaded && !priming) player?.Play();
    }

    public void Pause()
    {
        playing = false;
        if (loaded && !priming) player?.Pause();
    }

    public void Stop() { Pause(); Position = TimeSpan.Zero; }

    public void Close()
    {
        primeLimit.Stop();
        callback = null;
        audioStreams = [];
        source = null;
        requested = TimeSpan.Zero;
        NaturalDuration = Duration.Automatic;
        priming = playing = loaded = false;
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
            case 1009: // FIRSTFRAMEREADY
                UpdatePictureSize();
                break;
            case 14 when !loaded: // CANPLAY
                var seconds = player.GetDuration();
                if (player.HasVideo() == 0) { Fail(new IOException("Windows no dispone de un decodificador para este vídeo.")); return; }
                if (double.IsFinite(seconds) && seconds > 0) NaturalDuration = new Duration(TimeSpan.FromSeconds(seconds));
                loaded = true;
                audioStreams = ReadAudioStreams(player);
                // Al cambiar de pista antes del primer fotograma, algunos decodificadores
                // HEVC ignoran búsquedas en pausa. Inicializarlos en silencio una sola vez.
                if (AudioCount > 1 && player.SetMuted(1) >= 0 && player.Play() >= 0)
                {
                    priming = true;
                    primeLimit.Start();
                }
                else FinishOpening();
                break;
            case 13 when priming: // PLAYING
                player.Pause();
                break;
            case 9 when priming: // PAUSE
            case 19 when priming:
                FinishOpening();
                break;
            case 19: // ENDED
                player.Pause();
                playing = false;
                Ended?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    private void FinishOpening()
    {
        if (player == null) return;
        primeLimit.Stop();
        bool rewind = priming;
        priming = false;
        // Windows puede elegir la última pista AAC. Racha guarda la mezcla en la primera.
        if (AudioCount > 1) SelectAudio(0);
        UpdatePictureSize();
        if (rewind || requested > TimeSpan.Zero) Seek();
        player.SetMuted(muted ? 1 : 0);
        if (playing) player.Play();
        Opened?.Invoke(this, EventArgs.Empty);
    }

    private void UpdatePictureSize()
    {
        if (player == null) return;
        if (player.GetVideoAspectRatio(out int x, out int y) != 0 || x <= 0 || y <= 0)
        {
            if (player.GetNativeVideoSize(out x, out y) != 0 || x <= 0 || y <= 0) return;
        }
        double ratio = (double)x / y;
        if (ratio != pictureRatio)
        {
            pictureRatio = ratio;
            InvalidateArrange();
        }
        PaintVideo();
    }

    private bool PaintVideo()
    {
        if (player == null || hwnd == 0 || !GetClientRect(hwnd, out RectI rect) ||
            rect.Right < 2 || rect.Bottom < 2) return false;
        uint color = 0xff000000;
        return player.UpdateVideoStream(0, in rect, in color) >= 0;
    }

    private void ClickVideo() => Click?.Invoke(this, EventArgs.Empty);

    private sealed class VideoSurface(Preview owner) : HwndHost
    {
        protected override HandleRef BuildWindowCore(HandleRef parent)
        {
            const int flags = 0x40000000 | 0x10000000 | 0x04000000 | 0x0100 | 4;
            owner.hwnd = CreateWindowExW(0, "STATIC", "", flags, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
            if (owner.hwnd == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            if (owner.source != null) owner.OpenSource();
            return new HandleRef(this, owner.hwnd);
        }

        protected override void DestroyWindowCore(HandleRef child)
        {
            owner.Close();
            DestroyWindow(child.Handle);
            owner.hwnd = 0;
        }

        protected override nint WndProc(nint window, int msg, nint wParam, nint lParam, ref bool handled)
        {
            switch (msg)
            {
                case 0x0084 when owner.PassPointer: // WM_NCHITTEST
                    handled = true;
                    return -1; // HTTRANSPARENT
                case 0x0005: // WM_SIZE
                case 0x0018: // WM_SHOWWINDOW
                    owner.PaintVideo();
                    break;
                case 0x02E3: // WM_DPICHANGED_AFTERPARENT
                    owner.InvalidateArrange();
                    InvalidateRect(window, 0, true);
                    break;
                case 0x0201: // WM_LBUTTONDOWN
                    owner.ClickVideo();
                    handled = true;
                    return 0;
                case 0x0014: // WM_ERASEBKGND
                    if (wParam != 0 && GetClientRect(window, out RectI client))
                        FillRect(wParam, in client, GetStockObject(4));
                    handled = true;
                    return 1;
                case 0x000F: // WM_PAINT
                    nint dc = BeginPaint(window, out var paint);
                    if (dc == 0) break;
                    try
                    {
                        if (!owner.loaded || !owner.PaintVideo())
                            FillRect(dc, in paint.Area, GetStockObject(4));
                    }
                    finally { EndPaint(window, in paint); }
                    handled = true;
                    return 0;
            }
            return base.WndProc(window, msg, wParam, lParam, ref handled);
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Callback(Preview owner) : INotify
    {
        public int EventNotify(int kind, nint first, int hresult)
        {
            if (!owner.Dispatcher.HasShutdownStarted && kind is 5 or 9 or 10 or 13 or 14 or 19 or 1000 or 1009)
                owner.Dispatcher.BeginInvoke(new Action(() => owner.HandleEvent(this, kind, hresult)));
            return 0;
        }
    }

    [ComVisible(true), Guid("fee7c112-e776-42b5-9bbf-0048524e2bd5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface INotify { [PreserveSig] int EventNotify(int kind, nint first, int hresult); }

    [StructLayout(LayoutKind.Sequential)] private struct RectI { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Kind;
        [FieldOffset(8)] public nint Pointer;
    }
    [StructLayout(LayoutKind.Sequential)] private struct PaintData
    {
        public nint Device;
        public int Erase;
        public RectI Area;
        public int Restore, Incremental;
        public uint Reserved0, Reserved1, Reserved2, Reserved3, Reserved4, Reserved5, Reserved6, Reserved7;
    }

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
        void GetBalance(); void SetBalance(); void IsPlaybackRateSupported(); void FrameStep();
        void GetResourceCharacteristics(); void GetPresentationAttribute();
        [PreserveSig] int GetNumberOfStreams(out int count);
        [PreserveSig] int GetStreamAttribute(int stream, in Guid attribute, out PropVariant item);
        [PreserveSig] int GetStreamSelection(int stream, out int enabled);
        [PreserveSig] int SetStreamSelection(int stream, int enabled);
        [PreserveSig] int ApplyStreamSelections();
    }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant item);
    [DllImport("mfplat.dll")] private static extern int MFStartup(int version, int flags);
    [DllImport("mfplat.dll")] private static extern int MFShutdown();
    [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IAttributes attributes, uint count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(int ex, string cls, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32.dll")] private static extern nint BeginPaint(nint hwnd, out PaintData paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(nint hwnd, in PaintData paint);
    [DllImport("user32.dll")] private static extern int FillRect(nint dc, in RectI rect, nint brush);
    [DllImport("gdi32.dll")] private static extern nint GetStockObject(int index);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out RectI rect);
}
