using System.Runtime.InteropServices;
using static Obs;

internal sealed record AudioApp(string Target, string Label, int Volume, bool Enabled);

internal readonly record struct AudioTrack(string Name, nint Encoder)
{
    internal const int Bitrate = 192;
}

internal sealed record AudioInput(string Id, string Name, object Options, int Volume, bool IsMic = false)
{
    // La primera pista es la mezcla. OBS admite seis mezcladores, por lo que quedan
    // cinco independientes: juego o sistema, micrófono y hasta tres aplicaciones.
    internal static List<AudioInput> Plan(Settings cfg)
    {
        const string ProcessCapture = "wasapi_process_output_capture";
        var inputs = new List<AudioInput>(5);
        var executables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (cfg.SystemAudio)
            inputs.Add(new("wasapi_output_capture", "Sistema", new { device_id = "default" }, cfg.SystemVolume));
        else if (cfg.GameAudio)
        {
            inputs.Add(new(ProcessCapture, "Juego", new { window = cfg.Target, priority = 2 }, cfg.GameVolume));
            executables.Add(cfg.Target.Split(':').Last());
        }
        if (cfg.Mic)
        {
            string id = string.IsNullOrWhiteSpace(cfg.MicrophoneId) ? "default" : cfg.MicrophoneId;
            inputs.Add(new("wasapi_input_capture", "Micro", new { device_id = id }, cfg.MicVolume, true));
        }
        // El bucle WASAPI del sistema ya incluye el audio de las aplicaciones.
        if (cfg.SystemAudio || cfg.AudioApps == null) return inputs;
        int count = 0;
        foreach (var app in cfg.AudioApps)
        {
            if (count >= 3) break;
            if (app is not { Enabled: true } || string.IsNullOrWhiteSpace(app.Target)) continue;
            var parts = app.Target.Split(':');
            if (parts.Length != 3 || string.IsNullOrWhiteSpace(parts[2]) || !executables.Add(parts[2])) continue;
            string label = string.IsNullOrWhiteSpace(app.Label) ? parts[2] : app.Label.Trim();
            // El nombre se pasa también al multiplexor nativo. Evitar comillas y caracteres de control.
            string clean = new(label.Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.').Take(48).ToArray());
            inputs.Add(new(ProcessCapture, $"App {++count} {clean}".TrimEnd(),
                new { window = app.Target, priority = 2 }, app.Volume));
        }
        return inputs;
    }
}

internal sealed partial class Program
{
    readonly List<AudioInput> inputPlan;
    readonly List<nint> audioInputs = [];
    readonly List<AudioTrack> audioTracks = [];
    Timer? talkTimer;
    int lastTalkState;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int virtualKey);

    void ConnectAudio()
    {
        for (int i = 0; i < inputPlan.Count; i++)
        {
            AudioInput item = inputPlan[i];
            nint source = Create(item.Options, settings => obs_source_create(item.Id, item.Name, settings, 0), item.Name);
            audioInputs.Add(source);
            // Solo cambia el volumen en libobs. El volumen de Windows y del programa de origen no se toca.
            obs_source_set_volume(source, Math.Clamp(item.Volume, 0, 150) / 100f);
            int mask = 1 | (cfg.SeparateAudio ? 1 << (i + 1) : 0);
            obs_source_set_audio_mixers(source, mask);
            if (item.IsMic) ConfigureMicrophone(source);
            obs_set_output_source(i + 1, source);
        }
    }

    // El índice, desde cero, sigue exactamente el orden de AudioInput.Plan.
    // Lo consume Listen en el mismo hilo que crea y libera las fuentes.
    void SetLiveVolume(string command)
    {
        if (command.Length is < 10 or > 12 || command[8] != '|') return;
        int index = command[7] - '0';
        if ((uint)index >= (uint)audioInputs.Count ||
            !int.TryParse(command.AsSpan(9), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int percent) ||
            percent is < 0 or > 150) return;
        // El silencio de pulsar para hablar es independiente de la ganancia.
        obs_source_set_volume(audioInputs[index], percent / 100f);
    }

    void ConfigureMicrophone(nint source)
    {
        if (cfg.TalkKey != 0) obs_source_set_muted(source, 1);
        if (cfg.MonoMic)
        {
            const uint ForceMono = 1u << 1;
            obs_source_set_flags(source, obs_source_get_flags(source) | ForceMono);
        }
        if (cfg.Denoise)
        {
            nint filter = Create(new { method = "speex", suppress_level = Math.Clamp(cfg.SuppressionDb, -60, 0) },
                settings => obs_source_create_private("noise_suppress_filter_v2", "Speex", settings),
                "la supresión de ruido");
            try { obs_source_filter_add(source, filter); }
            finally { obs_source_release(filter); }
        }
        // Solo se consulta el estado de la tecla elegida mientras el micrófono está activo.
        if (cfg.TalkKey != 0)
        {
            lastTalkState = 0;
            talkTimer = new Timer(_ =>
            {
                int down = GetAsyncKeyState(cfg.TalkKey) < 0 ? 1 : 0;
                if (Interlocked.Exchange(ref lastTalkState, down) != down)
                    obs_source_set_muted(source, down == 1 ? (byte)0 : (byte)1);
            }, null, 0, 16);
        }
    }

    void ConnectAudioTracks()
    {
        // La salida replay_buffer necesita AAC aun cuando todas las fuentes están desactivadas.
        // Mode=test produce silencio en las mismas pistas sin abrir un solo dispositivo WASAPI.
        int count = cfg.SeparateAudio ? 1 + inputPlan.Count : 1;
        for (int i = 0; i < count; i++)
        {
            string name = i == 0 ? "Mezcla" : inputPlan[i - 1].Name;
            nuint index = (nuint)i;
            nint enc = Create(new { bitrate = AudioTrack.Bitrate },
                settings => obs_audio_encoder_create("ffmpeg_aac", name, settings, index, 0), "AAC " + name);
            audioTracks.Add(new(name, enc));
            obs_encoder_set_audio(enc, obs_get_audio());
            obs_output_set_audio_encoder(output, enc, index);
        }
    }

    void ReleaseAudio()
    {
        // Esperar al último callback antes de soltar la referencia nativa del micrófono.
        if (talkTimer != null)
        {
            talkTimer.DisposeAsync().AsTask().GetAwaiter().GetResult();
            talkTimer = null;
        }
        for (int i = 0; i < audioInputs.Count; i++)
        {
            obs_set_output_source(i + 1, 0);
            obs_source_release(audioInputs[i]);
        }
        audioInputs.Clear();
    }
}
