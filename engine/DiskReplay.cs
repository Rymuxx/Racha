using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using static Obs;

// Se reutilizan los paquetes que libobs ya ha intercalado para su salida de
// repetición corta. La duración larga se guarda en disco, sin decodificar.
internal sealed class DiskReplay : IDisposable
{
    // Protocolo local obs-ffmpeg-mux.exe, ffm_packet_info, OBS Studio 32.2.
    [StructLayout(LayoutKind.Sequential, Size = 32)]
    struct MuxPacket
    {
        public long Pts, Dts;
        public int Size, Index, Type;
        public byte Key;
    }
    const int PacketBytes = 32;
    const int MaxQueueBytes = 32 * 1024 * 1024;
    readonly record struct Block(byte[] Buffer, long Usec, MuxPacket Packet);
    readonly record struct Marker(long Pts, long Offset);

    // OPEN_NEW + DELETE_ON_CLOSE evita reutilizar archivos y no deja segmentos
    // al terminar, incluso si Windows tiene que finalizar el proceso.
    sealed class Segment
    {
        public FileStream Stream { get; }
        public List<Marker> Keys { get; } = [];
        public long Start { get; }
        int users = 1;
        public Segment(string folder, long start)
        {
            Start = start;
            string path = Path.Combine(folder, $".racha-{Guid.NewGuid():N}.tmp");
            Stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
                65536, FileOptions.SequentialScan | FileOptions.DeleteOnClose);
        }
        public void Retain() => Interlocked.Increment(ref users);
        public void Release()
        {
            if (Interlocked.Decrement(ref users) == 0) Stream.Dispose();
        }
    }

    readonly Settings cfg;
    readonly VideoEncoder video;
    readonly nint output, videoEncoder;
    readonly AudioTrack[] audioTracks;
    readonly Action<string> post;
    readonly PacketCallback callback;
    readonly Thread worker;
    readonly BlockingCollection<Block> queue = new(768);
    readonly List<Segment> segments = [];
    Task? export;
    long queuedBytes, requestedUsec, lastSys, latestVideo = -1;
    Segment? current;
    public volatile string? Error;

    public DiskReplay(Settings cfg, VideoEncoder video, nint output, nint videoEncoder, AudioTrack[] audioTracks, Action<string> post)
    {
        this.cfg = cfg;
        this.video = video;
        this.output = output;
        this.videoEncoder = videoEncoder;
        this.audioTracks = audioTracks;
        this.post = post;
        callback = OnEncoded;
        worker = new Thread(WriteLoop) { Name = "Racha · búfer de disco", IsBackground = true };
        worker.Start();
        obs_output_add_packet_callback(output, callback, 0);
    }

    public void RequestSave(bool paused) => Interlocked.Exchange(ref requestedUsec, paused ? 1 : os_gettime_ns() / 1000);

    // El callback corre bajo un mutex de libobs. Prohibido esperar al disco.
    void OnEncoded(nint _, in Encoded packet, nint timing, nint param)
    {
        if (Error != null) return;
        try
        {
            if (packet.Size == 0) return;
            if (packet.Size > 16 * 1024 * 1024 || packet.Type is not (0 or 1))
                throw new InvalidDataException("Paquete de codificación no compatible.");
            if (packet.Type == 0 && packet.TrackIndex >= (nuint)audioTracks.Length)
                throw new InvalidDataException("Índice de pista de audio no válido.");
            var info = new MuxPacket {
                Pts = packet.Pts, Dts = packet.Dts, Size = (int)packet.Size,
                Type = packet.Type == 1 ? 0 : 1, Key = packet.Key,
                Index = packet.Type == 0 ? (int)packet.TrackIndex : 0
            };
            var bytes = ArrayPool<byte>.Shared.Rent(PacketBytes + info.Size);
            if (Interlocked.Add(ref queuedBytes, bytes.Length) <= MaxQueueBytes)
            {
                MemoryMarshal.Write(bytes.AsSpan(), in info);
                Marshal.Copy(packet.Data, bytes, PacketBytes, info.Size);
                if (queue.TryAdd(new Block(bytes, packet.SystemUsec, info))) return;
            }
            Return(bytes);
            Error = "El disco no admite el ritmo de escritura. Usa otro disco o reduce los Mb/s.";
        }
        catch (Exception ex) { Error = "No se pudo procesar el vídeo. " + ex.Message; }
    }

    void Return(byte[] bytes)
    {
        Interlocked.Add(ref queuedBytes, -bytes.Length);
        ArrayPool<byte>.Shared.Return(bytes);
    }

    void WriteLoop()
    {
        try
        {
            while (!queue.IsCompleted && Error == null)
            {
                if (queue.TryTake(out var block, 250))
                {
                    try { Append(block); }
                    finally { Return(block.Buffer); }
                }
                var save = Interlocked.Read(ref requestedUsec);
                if (save == 0) continue;
                if (lastSys < save && os_gettime_ns() / 1000 - save < 1500000) continue;
                Interlocked.Exchange(ref requestedUsec, 0);
                if (latestVideo < 0 || segments.Count == 0)
                    post("!FAIL|Aún no hay vídeo en el búfer.");
                else Snapshot();
            }
        }
        catch (Exception ex) { Error = "No se pudo mantener el búfer de disco. " + ex.Message; }
    }

    void Append(Block block)
    {
        var info = block.Packet;
        bool key = info.Type == 0 && info.Key != 0;
        if (!key && segments.Count == 0) return;
        if (info.Type == 0) latestVideo = Math.Max(latestVideo, info.Pts);
        if (current == null || (key && info.Pts - current.Start >= cfg.Fps * 5L))
        {
            current?.Stream.Flush();
            current = new Segment(cfg.Folder, latestVideo);
            segments.Add(current);
            // Dejar en disco un fotograma clave previo al inicio seleccionado.
            long first = latestVideo - (long)(cfg.Seconds + 1) * cfg.Fps;
            while (segments.Count > 1 && segments[1].Start <= first)
            {
                segments[0].Release();
                segments.RemoveAt(0);
            }
        }
        if (key) current.Keys.Add(new Marker(info.Pts, current.Stream.Position));
        current.Stream.Write(block.Buffer, 0, PacketBytes + info.Size);
        lastSys = block.Usec;
    }

    void Snapshot()
    {
        long target = latestVideo + 1 - (long)cfg.Seconds * cfg.Fps;
        int from = -1;
        Marker selected = default;
        for (int i = 0; i < segments.Count; ++i)
            foreach (var key in segments[i].Keys)
                if (from < 0 || key.Pts <= target) { from = i; selected = key; }
        if (from < 0) { post("!FAIL|Aún no hay un fotograma clave."); return; }

        current?.Stream.Flush();
        current = null; // Los segmentos de la instantánea ya no reciben escrituras.
        var parts = segments.GetRange(from, segments.Count - from);
        foreach (var chunk in parts) chunk.Retain();
        export = Task.Run(() =>
        {
            string result;
            try { result = "!DONE|" + Export(parts, selected); }
            catch (Exception ex) { result = "!FAIL|No se pudo guardar el clip. " + ex.Message; }
            finally { foreach (var part in parts) part.Release(); }
            post(result);
        });
    }

    ProcessStartInfo MuxOptions(string path)
    {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "obs-ffmpeg-mux.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
        };
        // Vídeo SDR Rec.709, rango limitado y croma a la izquierda. Audio AAC estéreo.
        List<object> args = [path, 1, audioTracks.Length, video.Codec, video.Limit, cfg.Width, cfg.Height,
            1, 1, 1, 1, 1, 0, cfg.Fps, 1, 0, "aac"];
        foreach (var track in audioTracks)
            args.AddRange([track.Name, AudioTrack.Bitrate, 48000, obs_encoder_get_frame_size(track.Encoder),
                obs_encoder_get_priming_samples(track.Encoder), 2]);
        args.AddRange(["", ""]);
        foreach (object value in args) start.ArgumentList.Add(Convert.ToString(value, CultureInfo.InvariantCulture)!);
        return start;
    }

    static unsafe void Header(Stream pipe, int type, nint encoder, int index = 0)
    {
        if (obs_encoder_get_extra_data(encoder, out nint data, out nuint size) == 0 || size > 1_048_576)
            throw new InvalidDataException("Falta la cabecera del codificador.");
        var header = new MuxPacket { Type = type, Size = (int)size, Index = index };
        Span<byte> bytes = stackalloc byte[PacketBytes];
        MemoryMarshal.Write(bytes, in header);
        pipe.Write(bytes);
        pipe.Write(new ReadOnlySpan<byte>((void*)data, header.Size));
    }

    static void CopyPackets(Stream source, Stream pipe, long videoBase, long audioBase, ref byte[] buffer)
    {
        // Los segmentos de la instantánea son inmutables. Una consulta de
        // longitud por segmento basta incluso en los clips de veinte minutos.
        long remaining = source.Length - source.Position;
        while (remaining > 0)
        {
            source.ReadExactly(buffer.AsSpan(0, PacketBytes));
            MuxPacket info = MemoryMarshal.Read<MuxPacket>(buffer.AsSpan());
            if (info.Size <= 0 || info.Size > 16 * 1024 * 1024) throw new InvalidDataException("Paquete incompleto.");
            remaining -= PacketBytes + info.Size;
            if (buffer.Length < PacketBytes + info.Size)
            {
                var previous = buffer;
                buffer = ArrayPool<byte>.Shared.Rent(PacketBytes + info.Size);
                ArrayPool<byte>.Shared.Return(previous);
            }
            source.ReadExactly(buffer.AsSpan(PacketBytes, info.Size));
            long offset = info.Type == 0 ? videoBase : audioBase;
            info.Pts -= offset;
            info.Dts -= offset;
            if (info.Type == 1 && info.Pts + 1024 <= 0) continue;
            MemoryMarshal.Write(buffer.AsSpan(), in info);
            pipe.Write(buffer, 0, PacketBytes + info.Size);
        }
    }

    string Export(List<Segment> parts, Marker start)
    {
        string id = Guid.NewGuid().ToString("N");
        string path = Path.Combine(cfg.Folder, $".racha-{id}.part.mp4");
        string final = Path.Combine(cfg.Folder, $"Racha {DateTime.Now:yyyy-MM-dd HH-mm-ss} {id[..8]}.mp4");
        using (File.Open(path, FileMode.CreateNew, FileAccess.Write)) { }
        try
        {
            using var child = Process.Start(MuxOptions(path)) ?? throw new IOException("No se pudo abrir el multiplexor.");
            try
            {
                using (var pipe = new BufferedStream(child.StandardInput.BaseStream, 262144))
                {
                    Header(pipe, 0, videoEncoder);
                    for (int i = 0; i < audioTracks.Length; i++)
                        Header(pipe, 1, audioTracks[i].Encoder, i);
                    long soundStart = start.Pts * 48000 / cfg.Fps;
                    byte[] buffer = ArrayPool<byte>.Shared.Rent(262144);
                    try
                    {
                        foreach (var part in parts)
                        {
                            part.Stream.Position = part == parts[0] ? start.Offset : 0;
                            CopyPackets(part.Stream, pipe, start.Pts, soundStart, ref buffer);
                        }
                    }
                    finally { ArrayPool<byte>.Shared.Return(buffer); }
                }
                if (!child.WaitForExit(60000)) throw new TimeoutException("Escritura demasiado lenta.");
                if (child.ExitCode != 0 || !Program.ValidClip(path)) throw new IOException("Comprueba el espacio en disco.");
            }
            finally
            {
                if (!child.HasExited) { child.Kill(); child.WaitForExit(2500); }
            }
            ReplayTiming.LimitNewClip(path, cfg.Seconds, cfg.Fps);
            File.Move(path, final);
            return Path.GetFullPath(final);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    public void Dispose()
    {
        obs_output_remove_packet_callback(output, callback, 0);
        queue.CompleteAdding();
        worker.Join();
        while (queue.TryTake(out var block)) Return(block.Buffer);
        queue.Dispose();
        export?.GetAwaiter().GetResult();
        foreach (var part in segments) part.Release();
    }
}
