using System.Collections.Concurrent;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using static Obs;

internal sealed record Settings(string Folder, int Seconds, int Fps, int Cq, int Width, int Height,
    bool SystemAudio, bool GameAudio, bool Mic, string Mode, string Target, bool Cursor, long Hwnd = 0,
    bool DiskBuffer = false, bool Stretch = false, int MaxMbps = 0, bool HighQuality = false, string Codec = "h264",
    int GameVolume = 100, int MicVolume = 100, int SystemVolume = 100, string MicrophoneId = "default",
    bool MonoMic = false, int TalkKey = 0, bool Denoise = false, int SuppressionDb = -30,
    bool SeparateAudio = false, AudioApp[]? AudioApps = null, string VideoDevice = "auto", bool PreferCache = false)
{
    internal int Limit => MaxMbps > 0 ? Math.Clamp(MaxMbps, 8, 100) * 1000 :
        Math.Clamp((int)Math.Round(48 * (Width * Height / 3686400.0) * Math.Sqrt(Fps / 60.0)
         * Math.Pow(2, (20 - Cq) / 8.0)) * 1000, 10000, 64000);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool GetDiskFreeSpaceEx(string directory, out ulong available, nint total, nint free);

    static void CheckSpace(string folder, long bytes, string purpose)
    {
        string directory = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        if (!GetDiskFreeSpaceEx(directory, out ulong available, 0, 0))
            throw new IOException($"No se pudo consultar el espacio disponible para {purpose}.");
        if (available < (ulong)bytes)
            throw new IOException($"Se necesitan {bytes / 1073741824.0:F1} GiB libres para {purpose}.");
    }

    internal string Validate()
    {
        if (Codec is not ("h264" or "av1" or "hevc")) throw new Exception("Códec no válido.");
        if (Seconds is < 3 or > 1200 || Fps is < 15 or > 240 || Cq is < 1 or > 45 ||
            Width is < 64 or > 4096 || Height is < 64 or > 4096 || Width % 4 != 0 || Height % 2 != 0)
            throw new Exception("Parámetros de vídeo fuera de rango.");
        if (Mode is not ("window" or "monitor" or "test") || (Mode != "test" && string.IsNullOrWhiteSpace(Target)))
            throw new Exception("Selecciona una pantalla o una ventana.");
        if (GameAudio && (Mode is not ("window" or "test") || SystemAudio)) throw new Exception("El audio del juego requiere una ventana.");
        if (Mic && TalkKey is < 0 or > 254) throw new Exception("Selecciona una tecla válida para hablar.");
        if (!Path.IsPathFullyQualified(Folder)) throw new Exception("Selecciona una carpeta válida.");
        int tracks = 1 + (SeparateAudio ? AudioInput.Plan(this).Count : 0);
        long bound = (long)(Limit + tracks * AudioTrack.Bitrate) * 125 * (Seconds + 2);
        if (!DiskBuffer && Platform.FreeRam() < bound + 768L * 1024 * 1024)
            throw new Exception($"Libera al menos {bound / 1073741824.0 + 0.75:F1} GiB de RAM o acorta la duración del búfer.");
        Directory.CreateDirectory(Folder);
        string staging = Path.GetFullPath(RachaStaging.ForFolder(Folder));
        // Consultar las carpetas reales cubre volúmenes montados y el caso en
        // que el área de trabajo y la biblioteca quedan en discos distintos.
        // En el mismo volumen el movimiento final no necesita otra copia.
        const long margin = 256L * 1024 * 1024;
        CheckSpace(staging, (DiskBuffer ? 2 * bound : bound) + margin,
            DiskBuffer ? "el búfer de disco y la preparación del clip" : "la preparación del clip");
        CheckSpace(Folder, bound + margin, "guardar un clip en la biblioteca");
        return staging;
    }
}

internal sealed partial class Program : IDisposable
{
    static readonly string BundledRoot = Path.Combine(AppContext.BaseDirectory, "obs-studio");
    static readonly bool Portable = Directory.Exists(BundledRoot);
    static readonly string Root = Portable ? BundledRoot :
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "obs-studio");
    static readonly string Bin = Path.Combine(Root, "bin", "64bit");
    static readonly BlockingCollection<string> Commands = new();
    readonly Settings cfg;
    readonly string staging;
    readonly SignalCallback onSaved = (_, _) => Commands.Add("!SAVED");
    readonly Capture capture;
    DiskReplay? disk;
    nint encoder, output, signals, graphicsModule;
    bool started;
    long pending;
    string? ramPath;
    DateTime ramTime;
    Task? ramExport;

    Program(Settings settings, string staging)
    {
        cfg = settings;
        this.staging = staging;
        inputPlan = AudioInput.Plan(settings);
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
            string staging = cfg.Validate();
            Platform.Setup(Bin, Portable);
            using var program = new Program(cfg, staging);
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
    static void Module(string name, bool optional = false)
    {
        string dll = Path.Combine(Root, "obs-plugins", "64bit", name + ".dll").Replace('\\','/');
        string data = Path.Combine(Root, "data", "obs-plugins", name).Replace('\\','/');
        if (File.Exists(dll) && obs_open_module(out var mod, dll, data) == 0 && mod != 0 && obs_init_module(mod) != 0)
            return;
        if (!optional) throw new Exception($"No se pudo cargar {name}. Comprueba los componentes de captura.");
        Console.Error.WriteLine($"Módulo opcional no disponible: {name}");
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
    void Start()
    {
        if (obs_startup("en-US", 0, 0) == 0) throw new Exception("No se pudo iniciar libobs.");
        started = true;
        var a = new Audio { Rate = 48000, Speakers = 2 };
        if (obs_reset_audio(ref a) == 0) throw new Exception("Error al iniciar el audio.");
        graphicsModule = Marshal.StringToCoTaskMemUTF8("libobs-d3d11");
        var adapters = Platform.Adapters();
        uint preferred = cfg.VideoDevice switch
        {
            "nvidia" => Platform.Nvidia, "amd" => Platform.Amd, "intel" => Platform.Intel, _ => 0u
        };
        if (preferred != 0) adapters = adapters.OrderByDescending(gpu => gpu.Vendor == preferred).ToList();
        var v = new Video {
            GraphicsModule = graphicsModule, Adapter = adapters[0].Index,
            Fps = cfg.Fps, Denominator = 1, BaseWidth = cfg.Width, BaseHeight = cfg.Height,
            Width = cfg.Width, Height = cfg.Height, Format = 2, GpuConversion = 1,
            ColorSpace = 2, Range = 1, Scale = 2 // NV12, Rec.709 limitada, bicúbica
        };
        if (obs_reset_video(ref v) != 0) throw new Exception("No se pudo iniciar Direct3D 11.");
        obs_set_video_levels(300f, 1000f);
        Module("obs-ffmpeg");
        // AMF forma parte de obs-ffmpeg. Los demás módulos solo se usan si
        // existe el adaptador correspondiente o como respaldo por CPU.
        if (adapters.Any(a => a.Vendor == Platform.Nvidia)) Module("obs-nvenc", optional: true);
        if (adapters.Any(a => a.Vendor == Platform.Intel)) Module("obs-qsv11", optional: true);
        Module("obs-x264", optional: true);
        bool audioEnabled = cfg.Mode != "test" && inputPlan.Count > 0;
        if (audioEnabled) Module("win-wasapi");
        if (cfg.Mic && cfg.Denoise) Module("obs-filters");
        obs_post_load_modules();

        capture.Begin();
        if (audioEnabled) ConnectAudio();
        string problem = "Comprueba los componentes de captura y el controlador gráfico.";
        foreach (var choice in VideoEncoder.Candidates(cfg, adapters))
        {
            // Una GPU puede anunciar un códec pero rechazar la sesión al abrir
            // el codificador (perfil, resolución, límite de sesiones, etc.).
            if (Marshal.PtrToStringUTF8(obs_get_encoder_codec(choice.Id)) != choice.Codec) continue;
            if (StartOutput(choice, out problem))
            {
                Send("READY", $"{capture.Method} · {choice.Name} · {choice.Limit / 1000} Mb/s");
                return;
            }
            Console.Error.WriteLine($"{choice.Name}: {problem}");
            ReleaseOutput();
        }
        throw new Exception("No se pudo iniciar ningún codificador. " + problem);
    }

    bool StartOutput(VideoEncoder choice, out string problem)
    {
        problem = "No se pudo crear " + choice.Name + ".";
        nint data = obs_data_create_from_json(JsonSerializer.Serialize(choice.Options));
        if (data == 0) return false;
        try { encoder = obs_video_encoder_create(choice.Id, choice.Name, data, 0); }
        finally { obs_data_release(data); }
        if (encoder == 0) return false;
        obs_encoder_set_video(encoder, obs_get_video());
        output = Create(new {
            directory = staging, extension = "mp4", allow_spaces = true,
            max_time_sec = cfg.DiskBuffer ? 2 : cfg.Seconds + 1, max_size_mb = 0
        }, d => obs_output_create("replay_buffer", "Racha", d, 0), "el búfer");
        obs_output_set_video_encoder(output, encoder);
        ConnectAudioTracks();
        if (cfg.DiskBuffer) disk = new DiskReplay(cfg, staging, choice, output, encoder, audioTracks.ToArray(), Commands.Add);
        else
        {
            signals = obs_output_get_signal_handler(output);
            signal_handler_connect(signals, "saved", onSaved, 0);
        }
        if (obs_output_start(output) != 0) return true;
        problem = Marshal.PtrToStringUTF8(obs_output_get_last_error(output))
            ?? Marshal.PtrToStringUTF8(obs_encoder_get_last_error(encoder)) ?? problem;
        return false;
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
        // OBS sobrescribe el nombre recibido. Nunca se le pasa una ruta de la biblioteca.
        string format = $"racha-{Guid.NewGuid():N}";
        ramPath = Path.Combine(staging, format + ".mp4");
        ramTime = DateTime.Now;
        var settings = obs_data_create_from_json(JsonSerializer.Serialize(new { format }));
        try { obs_output_update(output, settings); }
        finally { obs_data_release(settings); }
        CallData data = default;
        if (proc_handler_call(obs_output_get_proc_handler(output), "save", ref data) == 0)
            throw new Exception("No se pudo guardar la repetición.");
        pending = Environment.TickCount64;
    }
    void Saved()
    {
        if (ramPath is not string path) return;
        CallData data = default;
        try
        {
            if (proc_handler_call(obs_output_get_proc_handler(output), "get_last_replay", ref data) == 0 ||
                calldata_get_string(ref data, "path", out nint name) == 0 ||
                Marshal.PtrToStringUTF8(name) is not string reported ||
                !string.Equals(Path.GetFullPath(reported), path, StringComparison.OrdinalIgnoreCase))
                return; // No aceptar una notificación tardía de otra solicitud.
        }
        finally { if (data.Stack != 0) bfree(data.Stack); }
        ramPath = null;
        DateTime capturedAt = ramTime;
        // Entre dos unidades el movimiento puede implicar copiar varios GiB.
        // Mantener disponibles los comandos y las notificaciones de la sesión.
        ramExport = Task.Run(() =>
        {
            try
            {
                if (!ValidClip(path))
                {
                    DiscardIncomplete(path);
                    throw new IOException("Comprueba el espacio y los permisos de la carpeta.");
                }
                Commands.Add("!DONE|" + PublishClip(cfg, path, capturedAt));
            }
            catch (Exception ex) { Commands.Add("!FAIL|No se pudo guardar el clip. " + ex.Message); }
        });
    }

    internal static void DiscardIncomplete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Console.Error.WriteLine("No se pudo retirar el archivo incompleto. " + ex.Message); }
    }

    internal static string PublishClip(Settings cfg, string path, DateTime capturedAt)
    {
        ReplayTiming.LimitNewClip(path, cfg.Seconds, cfg.Fps);
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                string id = Guid.NewGuid().ToString("N")[..8];
                string file = FormattableString.Invariant($"Racha {capturedAt:yyyy-MM-dd HH-mm-ss} {id}.mp4");
                string final = Path.GetFullPath(Path.Combine(cfg.Folder, file));
                try
                {
                    File.Move(path, final, overwrite: false);
                    return final;
                }
                catch (IOException) when (attempt < 4 && (File.Exists(final) || Directory.Exists(final))) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Si el destino se desconecta, conservar el MP4 completo y recuperable.
            throw new IOException($"No se pudo mover a la biblioteca. Puedes recuperar el clip en {path}", ex);
        }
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
                    if (line == "SAVE" || (line.Length <= 12 && line.StartsWith("VOLUME|", StringComparison.Ordinal)))
                        Commands.Add(line);
                }
            }
            finally { Commands.Add("STOP"); }
        }) { IsBackground = true }.Start();
        bool stop = false, lost = false;
        long closedAt = 0;
        long lastCheck = Environment.TickCount64;
        while (!stop || pending != 0)
        {
            if (Commands.TryTake(out var key, 1000))
            {
                if (key == "STOP") stop = true;
                else if (key == "!SAVED") { Saved(); if (closedAt != 0) stop = true; }
                else if (key.StartsWith("!DONE|", StringComparison.Ordinal))
                {
                    pending = 0;
                    ramExport = null;
                    Send("SAVED", key[6..]);
                    if (closedAt != 0) stop = true;
                }
                else if (key.StartsWith("!FAIL|", StringComparison.Ordinal))
                {
                    pending = 0;
                    ramExport = null;
                    Send("WARN", key[6..]);
                }
                else if (!stop && key == "SAVE") Save();
                else if (!stop && closedAt == 0 && key.StartsWith("VOLUME|", StringComparison.Ordinal))
                {
                    SetLiveVolume(key);
                    // No consultar ni cambiar el estado de vídeo al arrastrar cada deslizador.
                    if (Environment.TickCount64 - lastCheck < 1000) continue;
                }
            }
            long now = Environment.TickCount64;
            if (stop && pending == 0) break;
            if (cfg.Mode == "window" && (disk != null || ramPath == null))
                obs_output_pause(output, capture.Lost || capture.Closed ? (byte)1 : (byte)0);
            if (now - lastCheck < 1000 && key is not ("!CLOSED" or "!VISIBILITY")) continue;
            lastCheck = now;
            if (obs_output_active(output) == 0) throw new Exception("La codificación se detuvo. " + Marshal.PtrToStringUTF8(obs_output_get_last_error(output)));
            if (capture.Error != null) throw new Exception(capture.Error);
            if (disk?.Error is { } problem) throw new Exception(problem);
            if (ramPath is string expired && pending != 0 && now - pending > 120000)
            {
                ramPath = null;
                if (!ValidClip(expired)) DiscardIncomplete(expired);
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
            Send("STATS", $"{Platform.PrivateBytes() / 1048576}");
        }
    }
    void ReleaseOutput()
    {
        ramExport?.GetAwaiter().GetResult();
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
        foreach (var track in audioTracks) obs_encoder_release(track.Encoder);
        audioTracks.Clear();
        disk = null;
        signals = output = encoder = 0;
    }

    public void Dispose()
    {
        ReleaseOutput();
        capture.Dispose();
        ReleaseAudio();
        if (started) obs_shutdown();
        if (graphicsModule != 0) Marshal.FreeCoTaskMem(graphicsModule);
    }
}
