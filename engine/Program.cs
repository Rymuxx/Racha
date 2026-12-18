using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using static Obs;

internal sealed record Settings(string Folder, int Seconds, int Fps, int Cq, int Width, int Height,
    bool SystemAudio, bool GameAudio, bool Mic, string Mode, string Target, bool Cursor, long Hwnd = 0,
    bool DiskBuffer = false, bool Stretch = false, int MaxMbps = 0, bool HighQuality = false, string Codec = "h264")
{
    internal int Limit => MaxMbps > 0 ? Math.Clamp(MaxMbps, 8, 100) * 1000 :
        Math.Clamp((int)Math.Round(48 * (Width * Height / 3686400.0) * Math.Sqrt(Fps / 60.0)
         * Math.Pow(2, (20 - Cq) / 8.0)) * 1000, 10000, 64000);

    internal void Validate()
    {
        if (Codec is not ("h264" or "av1" or "hevc")) throw new Exception("Códec no válido.");
        if (Seconds is < 3 or > 1200 || Fps is < 15 or > 240 || Cq is < 1 or > 45 ||
            Width is < 64 or > 4096 || Height is < 64 or > 4096 || Width % 4 != 0 || Height % 2 != 0)
            throw new Exception("Parámetros de vídeo fuera de rango.");
        if (Mode is not ("window" or "monitor" or "test") || (Mode != "test" && string.IsNullOrWhiteSpace(Target)))
            throw new Exception("Selecciona una pantalla o una ventana.");
        if (GameAudio && (Mode != "window" || SystemAudio)) throw new Exception("El audio del juego requiere una ventana.");
        if (!Path.IsPathFullyQualified(Folder)) throw new Exception("Selecciona una carpeta válida.");
        long bound = (long)(Limit + 192) * 125 * (Seconds + 2);
        if (!DiskBuffer && Platform.FreeRam() < bound + 768L * 1024 * 1024)
            throw new Exception($"Libera al menos {bound / 1073741824.0 + 0.75:F1} GiB de RAM o acorta la duración del búfer.");
        Directory.CreateDirectory(Folder);
        if (DiskBuffer)
        {
            long space = checked(2 * bound + 256L * 1024 * 1024);
            if (new DriveInfo(Path.GetPathRoot(Folder)!).AvailableFreeSpace < space)
                throw new Exception($"Se necesitan {space / 1073741824.0:F1} GiB libres en disco para el búfer y un clip.");
        }
    }
}

internal sealed class Program : IDisposable
{
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio");
    static readonly string Bin = Path.Combine(Root, "bin", "64bit");
    static readonly BlockingCollection<string> Commands = new();
    readonly Settings cfg;
    readonly SignalCallback onSaved = (_, _) => Commands.Add("!SAVED");
    readonly List<nint> audioInputs = [];
    readonly Capture capture;
    DiskReplay? disk;
    nint encoder, audio, output, signals, graphicsModule;
    bool started;
    long pending;

    Program(Settings settings)
    {
        cfg = settings;
        capture = new Capture(cfg)
        {
            OnClosed = () => Commands.Add("!CLOSED"),
            OnVisibilityChange = () => Commands.Add("!VISIBILITY")
        };
    }
    static void Send(string key, string value)
    {
        Console.WriteLine("CLIP|" + key + "|" + value.Replace('\r',' ').Replace('\n',' ').Replace('|', ' '));
        Console.Out.Flush();
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.InputEncoding = new UTF8Encoding(false);
            if (args.Length is not (1 or 2)) throw new Exception("Inicia el motor desde Racha.");
            string json = args[0] == "-" ? Console.ReadLine() ?? "" : File.ReadAllText(args[0]);
            var cfg = JsonSerializer.Deserialize<Settings>(json.TrimStart('\uFEFF')) ?? throw new Exception("Configuración no válida.");
            cfg = cfg with { Width = cfg.Width & ~3, Height = cfg.Height & ~1, Hwnd = args.Length==2 ? long.Parse(args[1]) : 0 };
            cfg.Validate();
            Platform.Setup(Bin);
            using var program = new Program(cfg);
            program.Start();
            program.Listen();
            return 0;
        }
        catch (Exception ex)
        {
            Send("ERROR", ex.Message);
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
    static void Module(string name)
    {
        string dll = Path.Combine(Root, "obs-plugins", "64bit", name + ".dll").Replace('\\','/');
        string data = Path.Combine(Root, "data", "obs-plugins", name).Replace('\\','/');
        if (obs_open_module(out var mod, dll, data) != 0 || mod == 0 || obs_init_module(mod) == 0)
            throw new Exception($"No se pudo cargar {name}. Comprueba OBS Studio 32 y el controlador NVIDIA.");
    }
    static nint Create(object settings, Func<nint, nint> create, string name)
    {
        nint data = obs_data_create_from_json(JsonSerializer.Serialize(settings));
        if (data == 0) throw new Exception("Configuración no válida de " + name);
        try
        {
            nint result = create(data);
            if (result == 0) throw new Exception("No se pudo inicializar " + name);
            return result;
        }
        finally { obs_data_release(data); }
    }
    void AddAudio(string id, string name, object data)
    {
        nint source = Create(data, settings => obs_source_create(id, name, settings, 0), name);
        audioInputs.Add(source);
        obs_source_set_audio_mixers(source, 1);
        obs_set_output_source(audioInputs.Count, source);
    }
    void Start()
    {
        if (obs_startup("en-US", 0, 0) == 0) throw new Exception("No se pudo iniciar libobs.");
        started = true;
        var a = new Audio { Rate = 48000, Speakers = 2 };
        if (obs_reset_audio(ref a) == 0) throw new Exception("Error al iniciar el audio.");
        graphicsModule = Marshal.StringToCoTaskMemUTF8("libobs-d3d11");
        var v = new Video {
            GraphicsModule = graphicsModule, Adapter = Platform.NvidiaAdapter(),
            Fps = cfg.Fps, Denominator = 1, BaseWidth = cfg.Width, BaseHeight = cfg.Height,
            Width = cfg.Width, Height = cfg.Height, Format = 2, GpuConversion = 1,
            ColorSpace = 2, Range = 1, Scale = 2 // NV12, Rec.709 limitada, bicúbica
        };
        if (obs_reset_video(ref v) != 0) throw new Exception("No se pudo iniciar Direct3D 11.");
        obs_set_video_levels(300f, 1000f);
        Module("obs-ffmpeg");
        Module("obs-nvenc");
        bool audioEnabled = cfg.Mode != "test" && (cfg.SystemAudio || cfg.GameAudio || cfg.Mic);
        if (audioEnabled) Module("win-wasapi");
        obs_post_load_modules();

        capture.Begin();
        if (audioEnabled)
        {
            if (cfg.SystemAudio) AddAudio("wasapi_output_capture", "Sistema", new { device_id = "default" });
            if (cfg.GameAudio) AddAudio("wasapi_process_output_capture", "Juego", new { window = cfg.Target, priority = 2 });
            if (cfg.Mic) AddAudio("wasapi_input_capture", "Micro", new { device_id = "default" });
        }
        encoder = Create(new {
            rate_control = "CQVBR", target_quality = cfg.Cq, max_bitrate = cfg.Limit, bitrate = cfg.Limit,
            preset = cfg.HighQuality ? "p5" : "p4", profile = cfg.Codec == "h264" ? "high" : "main",
            tune = "hq", keyint_sec = 1, bf = 2, multipass = "disabled",
            lookahead = false, adaptive_quantization = cfg.HighQuality
        }, d => obs_video_encoder_create($"obs_nvenc_{cfg.Codec}_tex", cfg.Codec.ToUpperInvariant(), d, 0), $"NVENC {cfg.Codec}");
        obs_encoder_set_video(encoder, obs_get_video());
        // replay_buffer requiere las dos pistas. Sin fuentes se codifica silencio.
        audio = Create(new { bitrate = 192 }, d => obs_audio_encoder_create("ffmpeg_aac", "AAC", d, 0, 0), "AAC");
        obs_encoder_set_audio(audio, obs_get_audio());

        output = Create(new {
            directory = cfg.Folder, extension = "mp4", allow_spaces = true,
            max_time_sec = cfg.DiskBuffer ? 3 : cfg.Seconds + 1, max_size_mb = 0
        }, d => obs_output_create("replay_buffer", "Racha", d, 0), "el búfer");
        obs_output_set_video_encoder(output, encoder);
        obs_output_set_audio_encoder(output, audio, 0);
        if (cfg.DiskBuffer) disk = new DiskReplay(cfg, output, encoder, audio, Commands.Add);
        else
        {
            signals = obs_output_get_signal_handler(output);
            signal_handler_connect(signals, "saved", onSaved, 0);
        }
        if (obs_output_start(output) == 0)
            throw new Exception("No se pudo iniciar NVENC. " + (Marshal.PtrToStringUTF8(obs_output_get_last_error(output))
                ?? Marshal.PtrToStringUTF8(obs_encoder_get_last_error(encoder)) ?? "Comprueba el controlador NVIDIA."));
        var codec = cfg.Codec == "h264" ? "H.264" : cfg.Codec.ToUpperInvariant();
        Send("READY", $"{capture.Method} · NVENC {codec} · {cfg.Limit / 1000} Mb/s");
    }
    void Save()
    {
        if (pending != 0) { Send("WARN", "Ya se está guardando un clip."); return; }
        if (disk != null)
        {
            pending = Environment.TickCount64;
            disk.RequestSave(capture.Lost || capture.Closed);
            return;
        }
        // El procedimiento save de libobs solo acepta solicitudes con la salida en marcha.
        if (obs_output_pause(output, 0) == 0) { Send("WARN", "No se pudo reanudar la captura."); return; }
        // El multiplexor de OBS reemplaza nombres repetidos. Usamos un nombre único en cada pulsación.
        var id = Guid.NewGuid().ToString("N")[..8];
        var settings = obs_data_create_from_json(JsonSerializer.Serialize(new { format = "Racha %CCYY-%MM-%DD %hh-%mm-%ss " + id }));
        try { obs_output_update(output, settings); }
        finally { obs_data_release(settings); }
        CallData data = default;
        if (proc_handler_call(obs_output_get_proc_handler(output), "save", ref data) == 0)
            throw new Exception("No se pudo guardar la repetición.");
        pending = Environment.TickCount64;
    }
    void Saved()
    {
        pending = 0;
        CallData data = default;
        try
        {
            if (proc_handler_call(obs_output_get_proc_handler(output), "get_last_replay", ref data) != 0 &&
                calldata_get_string(ref data, "path", out nint name) != 0 &&
                Marshal.PtrToStringUTF8(name) is string path &&
                ValidClip(path))
            {
                ReplayTiming.LimitNewClip(path, cfg.Seconds, cfg.Fps);
                Send("SAVED", Path.GetFullPath(path));
                return;
            }
        }
        finally { if (data.Stack != 0) bfree(data.Stack); }
        Send("WARN", "No se pudo escribir el clip. Comprueba el espacio y los permisos de la carpeta.");
    }

    // El multiplexor puede terminar sin escribir la cabecera final si se agota
    // el espacio. Basta leer el índice de cajas MP4, incluso en clips de >4 GiB.
    internal static bool ValidClip(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            Span<byte> header = stackalloc byte[16];
            bool videoData = false, index = false;
            while (file.Position <= file.Length - 8)
            {
                var start = file.Position;
                file.ReadExactly(header[..8]);
                long size = BinaryPrimitives.ReadUInt32BigEndian(header);
                if (size == 1)
                {
                    file.ReadExactly(header[8..]);
                    size = BinaryPrimitives.ReadInt64BigEndian(header[8..]);
                }
                if (size < file.Position - start || size > file.Length - start) return false;
                if (header[4..8].SequenceEqual("mdat"u8) && size > 16) videoData = true;
                if (header[4..8].SequenceEqual("moov"u8) && size > 16) index = true;
                file.Position = start + size;
            }
            return videoData && index;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
    void Listen()
    {
        new Thread(() =>
        {
            try
            {
                while (Console.ReadLine() is { } line)
                {
                    if (line == "STOP") break;
                    if (line == "SAVE") Commands.Add(line);
                }
            }
            finally { Commands.Add("STOP"); }
        }) { IsBackground = true }.Start();
        bool stop = false, lost = false;
        long closedAt = 0;
        long lastCheck = Environment.TickCount64;
        using var self = Process.GetCurrentProcess();
        while (!stop || pending != 0)
        {
            if (Commands.TryTake(out var key, 1000))
            {
                if (key == "STOP") stop = true;
                else if (key == "!SAVED") { Saved(); if (closedAt != 0) stop = true; }
                else if (key.StartsWith("!DONE|", StringComparison.Ordinal))
                {
                    pending = 0;
                    Send("SAVED", key[6..]);
                    if (closedAt != 0) stop = true;
                }
                else if (key.StartsWith("!FAIL|", StringComparison.Ordinal))
                {
                    pending = 0;
                    Send("WARN", key[6..]);
                }
                else if (!stop && key == "SAVE") Save();
            }
            long now = Environment.TickCount64;
            if (stop && pending == 0) break;
            if (cfg.Mode == "window" && (disk != null || pending == 0))
                obs_output_pause(output, capture.Lost || capture.Closed ? (byte)1 : (byte)0);
            if (now - lastCheck < 1000 && key is not ("!CLOSED" or "!VISIBILITY")) continue;
            lastCheck = now;
            if (obs_output_active(output) == 0) throw new Exception("La codificación se detuvo. " + Marshal.PtrToStringUTF8(obs_output_get_last_error(output)));
            if (capture.Error != null) throw new Exception(capture.Error);
            if (disk?.Error is { } problem) throw new Exception(problem);
            if (disk == null && pending != 0 && now - pending > 120000)
            {
                pending = 0;
                Send("WARN", "No se pudo confirmar el guardado. Comprueba el espacio libre y la carpeta de clips.");
            }
            if (capture.Closed && closedAt == 0)
            {
                closedAt = now;
                ReleaseAudio();
                Send("CLOSED", "El juego se ha cerrado. Tienes 15 segundos para guardar el último clip.");
            }
            if (closedAt != 0 && now - closedAt >= 15000)
            {
                if (pending == 0) { Send("WARN", "Captura detenida al cerrar el juego."); break; }
                stop = true;
            }
            if (closedAt == 0 && capture.Lost != lost)
            {
                lost = capture.Lost;
                if(cfg.Mode=="window") Send("VISIBILITY",lost?"0":"1");
                else Send("WARN", lost ? "No se recibe imagen de la pantalla." : "Se ha recuperado la imagen.");
            }
            self.Refresh();
            Send("STATS", $"{self.PrivateMemorySize64 / 1048576}");
        }
    }
    void ReleaseAudio()
    {
        for (int i = 0; i < audioInputs.Count; i++)
        {
            obs_set_output_source(i + 1, 0);
            obs_source_release(audioInputs[i]);
        }
        audioInputs.Clear();
    }

    public void Dispose()
    {
        if (output != 0)
        {
            disk?.Dispose();
            if (obs_output_active(output) != 0)
            {
                obs_output_stop(output);
                for (int i = 0; i < 100 && obs_output_active(output) != 0; i++) Thread.Sleep(20);
                if (obs_output_active(output) != 0) obs_output_force_stop(output);
            }
            if (signals != 0) signal_handler_disconnect(signals, "saved", onSaved, 0);
            obs_output_release(output);
        }
        if (encoder != 0) obs_encoder_release(encoder);
        if (audio != 0) obs_encoder_release(audio);
        capture.Dispose();
        ReleaseAudio();
        if (started) obs_shutdown();
        if (graphicsModule != 0) Marshal.FreeCoTaskMem(graphicsModule);
    }
}
