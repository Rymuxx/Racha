// Las propiedades y los identificadores corresponden a los módulos de OBS 32.2.
// Cada opción conserva el vídeo NV12, un GOP de un segundo y el límite de tasa.
internal sealed record VideoEncoder(string Id, string Codec, string Backend, int Limit, object Options)
{
    internal string Name => Backend + " " + (Codec == "h264" ? "H.264" : Codec.ToUpperInvariant());

    internal static IEnumerable<VideoEncoder> Candidates(Settings cfg, List<Platform.Adapter> adapters)
    {
        // Solo una fuente sintética admite forzar la ruta de pruebas.
        string? test = cfg.Mode == "test" ? Environment.GetEnvironmentVariable("RACHA_TEST_ENCODER") : null;
        if (test != "x264" && cfg.VideoDevice!="cpu")
        {
            foreach (uint vendor in adapters.Select(a => a.Vendor).Distinct())
            {
                if (cfg.Codec != "h264" && test != "h264" && Hardware(cfg, vendor, cfg.Codec) is { } preferred)
                    yield return preferred;
                if (Hardware(cfg, vendor, "h264") is { } compatible) yield return compatible;
            }
        }

        // En obs-x264 VBR combina CRF con VBV. El modo llamado CRF elimina el
        // límite, lo cual invalidaría la reserva de espacio calculada para el búfer.
        yield return new("obs_x264", "h264", "x264", cfg.Limit, new {
            rate_control = "VBR", crf = cfg.Cq, bitrate = cfg.Limit,
            preset = cfg.HighQuality ? "veryfast" : "superfast", profile = "high", keyint_sec = 1, bf = 2
        });
    }

    static VideoEncoder? Hardware(Settings cfg, uint vendor, string codec)
    {
        int limit = cfg.Limit;
        string profile = codec == "h264" ? "high" : "main";
        switch (vendor)
        {
            case Platform.Nvidia:
                return new($"obs_nvenc_{codec}_tex", codec, "NVENC", limit, new {
                    rate_control = "CQVBR", target_quality = cfg.Cq, max_bitrate = limit, bitrate = limit,
                    preset = cfg.HighQuality ? "p5" : "p4", profile,
                    tune = "hq", keyint_sec = 1, bf = 2, multipass = "disabled",
                    lookahead = false, adaptive_quantization = cfg.HighQuality
                });
            case Platform.Amd:
                // texture-amf programa el pico de VBR al 150 % de la tasa objetivo.
                string amf = codec == "hevc" ? "h265" : codec;
                return new($"{amf}_texture_amf", codec, "AMF", limit, new {
                    rate_control = "VBR", bitrate = limit * 2 / 3, profile, keyint_sec = 1,
                    preset = cfg.HighQuality ? "quality" : "balanced", pre_analysis = false
                });
            case Platform.Intel:
                // El módulo QSV de OBS 32 almacena las tasas en mfxU16 (kb/s).
                limit = Math.Min(limit, 65000);
                string id = codec == "h264" ? "obs_qsv11_v2" : $"obs_qsv11_{codec}";
                return new(id, codec, "QSV", limit, new {
                    rate_control = "VBR", bitrate = limit * 2 / 3, max_bitrate = limit,
                    profile, keyint_sec = 1, bframes = 2, target_usage = cfg.HighQuality ? "TU3" : "TU4"
                });
            default:
                return null;
        }
    }
}
