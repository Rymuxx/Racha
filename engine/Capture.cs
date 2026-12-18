using System.Runtime.InteropServices;
using System.Numerics;
using static Obs;

internal sealed class Capture : IDisposable
{
    readonly Settings cfg;
    const int Bgra = 5; // GS_BGRA
    readonly DrawCallback draw;
    readonly ManualResetEventSlim ready = new();
    readonly nint[] noise = new nint[6];
    nint target, dup, wgc, effect, image, drawTech;
    bool added;
    int frame;
    long retry;
    long missing;
    int owner;
    string windowClass = "";
    public volatile bool Lost;
    public volatile bool Closed;
    public Action? OnClosed;
    public Action? OnVisibilityChange;
    public volatile string? Error;
    public string Method { get; private set; } = "";

    public Capture(Settings settings)
    {
        cfg = settings;
        draw = Draw;
    }

    static nint FindWindow(string target)
    {
        var fields = target.Split(':').Select(f => f.Replace("#3A", ":").Replace("#22", "#")).ToArray();
        if (fields.Length != 3 || string.IsNullOrEmpty(fields[2])) return 0;
        // WINDOW_PRIORITY_EXE conserva el proceso elegido si cambia el título.
        return ms_find_window_top_level(1, 2, fields[1], fields[0], fields[2]);
    }

    public void Begin()
    {
        if (cfg.Mode != "test")
        {
            target = cfg.Mode == "window" ? (cfg.Hwnd != 0 ? (nint)cfg.Hwnd : FindWindow(cfg.Target)) : Platform.FindMonitor(cfg.Target);
            if (cfg.Mode == "window" && !Platform.IsWindow(target)) target=0;
            if (target == 0) throw new Exception("No se encontró el destino. Actualiza la lista y vuelve a elegirlo.");
            if (cfg.Mode == "window" && Platform.IsIconic(target))
                throw new Exception("Restaura la ventana del juego para comenzar.");
            if (cfg.Mode == "window")
            {
                owner = Platform.WindowProcess(target);
                windowClass = Platform.WindowClass(target);
                if (owner == 0 || windowClass.Length == 0) throw new Exception("La ventana del juego ya no está disponible.");
            }
        }
        drawTech = Marshal.StringToCoTaskMemUTF8("Draw");
        obs_add_main_render_callback(draw, 0);
        added = true;
        if (!ready.Wait(9000)) throw new Exception("No llegaron fotogramas. Prueba el modo ventana sin bordes o una pantalla.");
        if (Error != null) throw new Exception(Error);
    }

    // libobs mantiene Direct3D y el dispatcher WinRT en este hilo. No se transfieren
    // fotogramas a .NET. El callback solo manipula referencias nativas a texturas.
    void Draw(nint _, int width, int height)
    {
        if (Error != null) return;
        try
        {
            bool rendered = DrawFrame(width, height);
            bool changed = Lost == rendered;
            Lost = !rendered;
            if (changed && ready.IsSet && !Closed && cfg.Mode == "window") OnVisibilityChange?.Invoke();
            if (rendered && !ready.IsSet) ready.Set();
        }
        catch (Exception ex) { Error = ex.Message; ready.Set(); }
    }

    bool DrawFrame(int width, int height)
    {
        if (cfg.Mode == "test")
        {
            Method = "Prueba";
            if (cfg.Target == "stress")
                Paint(TestTexture(), width, height, width == 1280 && height == 720);
            else
            {
                var color = new Vector4(.1f, .35f + .2f * MathF.Sin(frame++ * .03f), .45f, 1f);
                gs_clear(1, in color, 1, 0);
            }
            return true;
        }
        bool window = cfg.Mode == "window";
        if (window && Closed) return false;
        if (window && (target == 0 || Platform.WindowProcess(target) != owner))
        {
            if (wgc != 0) { winrt_capture_free(wgc); wgc = 0; }
            long now = Environment.TickCount64;
            if (missing == 0) { missing = now; retry = 0; }
            if (now < retry) return false;
            retry = now + 200;
            // Algunos juegos recrean su HWND al cambiar de modo de pantalla.
            // Nunca saltar a otra aplicación ni al escritorio durante la espera.
            target = Platform.RecreatedWindow(owner, windowClass);
            if (target == 0)
            {
                if (now - missing > 3000 || !Platform.Running(owner))
                {
                    Closed = true;
                    OnClosed?.Invoke();
                }
                return false;
            }
            missing = retry = 0;
        }
        // Al minimizar, WGC conserva la última textura. Mostrarla hasta la pausa
        // evita sustituir un fotograma válido por negro durante la transición.
        bool hidden = window && (Platform.IsIconic(target) || !Platform.IsWindowVisible(target));
        if (hidden && wgc == 0) return false;
        if (wgc == 0 && dup == 0)
        {
            if (Environment.TickCount64 < retry) return false;
            retry = Environment.TickCount64 + 1500;
            if (!window && !cfg.Cursor)
            {
                int index = gs_duplicator_get_monitor_index(target);
                if (index >= 0 && gs_get_duplicator_monitor_info(index, out var info) != 0 && info.Rotation == 0)
                    dup = gs_duplicator_create(index);
            }
            if (dup == 0) OpenWinRt();
            else Method = "DXGI";
            if (dup == 0 && wgc == 0) return false;
        }
        nint texture = 0;
        if (dup != 0)
        {
            if (gs_duplicator_update_frame(dup) == 0 || gs_duplicator_get_color_space(dup) != 0)
            {
                gs_duplicator_destroy(dup);
                dup = 0;
                OpenWinRt();
                return false;
            }
            texture = gs_duplicator_get_texture(dup);
            if (texture == 0) return false;
        }
        if (wgc != 0 && winrt_capture_active(wgc) == 0)
        {
            winrt_capture_free(wgc);
            wgc = 0;
            return false;
        }
        int w = texture != 0 ? gs_texture_get_width(texture) : winrt_capture_width(wgc);
        int h = texture != 0 ? gs_texture_get_height(texture) : winrt_capture_height(wgc);
        if (w <= 0 || h <= 0) return false;
        bool transformed = width != w || height != h;
        if (transformed)
        {
            float sx = (float)width / w, sy = (float)height / h;
            if (!cfg.Stretch) sx = sy = Math.Min(sx, sy);
            gs_matrix_push();
            if (!cfg.Stretch) gs_matrix_translate3f((width - w * sx) / 2f, (height - h * sy) / 2f, 0);
            gs_matrix_scale3f(sx, sy, 1);
        }
        if (texture != 0) Paint(texture, w, h, !transformed);
        else
        {
            // WGC mezcla con ONE, INVSRCALPHA sobre una textura que libobs
            // acaba de borrar a cero. Somos la única capa, basta escribirla.
            gs_enable_blending(0);
            winrt_capture_render(wgc);
            gs_enable_blending(1);
        }
        if (transformed) gs_matrix_pop();
        return !hidden;
    }

    void OpenWinRt()
    {
        Method = "WGC";
        wgc = cfg.Mode == "window" ? winrt_capture_init_window(cfg.Cursor ? 1 : 0, target, 1, 0)
                                   : winrt_capture_init_monitor(cfg.Cursor ? 1 : 0, target, 0);
    }

    void Paint(nint texture, int width, int height, bool nativeSize)
    {
        // DXGI SDR a tamaño nativo ya entrega el formato y el espacio de color
        // del destino. Copiar en GPU evita muestrear y sombrear cada píxel.
        if (nativeSize && gs_texture_get_color_format(texture) == Bgra)
        {
            nint dst = gs_get_render_target();
            if (dst != 0 && gs_texture_get_color_format(dst) == Bgra &&
                gs_texture_get_width(dst) == width && gs_texture_get_height(dst) == height)
            {
                gs_copy_texture(dst, texture);
                return;
            }
        }
        if (effect == 0)
        {
            effect = obs_get_base_effect(2);
            image = gs_effect_get_param_by_name(effect, "image");
        }
        byte previous = gs_framebuffer_srgb_enabled();
        gs_enable_framebuffer_srgb(1);
        gs_enable_blending(0);
        gs_effect_set_texture_srgb(image, texture);
        while (gs_effect_loop(effect, drawTech) != 0) gs_draw_sprite(texture, 0, width, height);
        gs_enable_blending(1);
        gs_enable_framebuffer_srgb(previous);
    }

    unsafe nint TestTexture()
    {
        int i = frame++ % noise.Length;
        if (noise[i] == 0)
        {
            byte[] pattern = new byte[1280 * 720 * 4];
            new Random(i).NextBytes(pattern);
            fixed (byte* ptr = pattern)
            {
                nint address = (nint)ptr;
                noise[i] = gs_texture_create(1280, 720, Bgra, 1, ref address, 0);
            }
        }
        return noise[i];
    }

    public void Dispose()
    {
        if (added)
        {
            obs_remove_main_render_callback(draw, 0);
            obs_queue_task(1, _ =>
            {
                if (wgc != 0) winrt_capture_free(wgc);
                obs_enter_graphics();
                if (dup != 0) gs_duplicator_destroy(dup);
                foreach (var t in noise) if (t != 0) gs_texture_destroy(t);
                obs_leave_graphics();
            }, 0, 1);
        }
        if (drawTech != 0) Marshal.FreeCoTaskMem(drawTech);
        ready.Dispose();
    }
}
