using System.Buffers.Binary;

// El búfer de OBS se vacía por GOP completo. Guardamos un GOP de margen y
// desplazamos el inicio visible del MP4 al instante solicitado, sin tocar mdat.
// Se aceptan solo las cabeceras que escribe el multiplexor local (versión 0).
internal static class ReplayTiming
{
    readonly record struct Box(string Type, long Start, long Data, long End);
    readonly record struct Patch(long Offset, byte[] Original, byte[] Updated);
    static void Check(bool good) { if (!good) throw new InvalidDataException(); }
    static uint U32(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt32BigEndian(b);
    static void Put(Span<byte> b, long value) => BinaryPrimitives.WriteUInt32BigEndian(b, checked((uint)value));

    static List<Box> Children(FileStream file, Box parent)
    {
        List<Box> boxes = [];
        Span<byte> header = stackalloc byte[16];
        for (long pos = parent.Data; pos < parent.End;)
        {
            Check(boxes.Count < 128 && pos <= parent.End - 8);
            file.Position = pos;
            file.ReadExactly(header[..8]);
            long len = U32(header);
            if (len == 1)
            {
                file.ReadExactly(header[8..]);
                len = BinaryPrimitives.ReadInt64BigEndian(header[8..]);
            }
            Check(len >= file.Position - pos && len <= parent.End - pos);
            boxes.Add(new Box(System.Text.Encoding.ASCII.GetString(header[4..8]), pos, file.Position, pos + len));
            pos += len;
        }
        return boxes;
    }
    static Box Child(FileStream file, Box parent, string name) =>
        Children(file, parent).Single(b => b.Type == name);

    static byte[] Header(FileStream file, Box box, int size)
    {
        Check(box.Data + size <= box.End);
        file.Position = box.Data;
        byte[] data = new byte[size];
        file.ReadExactly(data);
        Check(data[0] == 0);
        return data;
    }
    static void SetDuration(List<Patch> changes, long position, long old, long value)
    {
        byte[] before = new byte[4], after = new byte[4];
        Put(before, old);
        Put(after, value);
        changes.Add(new Patch(position, before, after));
    }

    // Los tiempos de tkhd y segment_duration están en la escala de la película.
    // media_time usa la escala de cada pista e incluye su desfase de composición
    // (B-frames para vídeo, retardo del codificador para audio).
    static void AdjustTrack(FileStream file, Box track, long movieScale, long desired,
        int fps, long dropFrames, bool video, List<Patch> changes)
    {
        var tk = Child(file, track, "tkhd");
        long old = U32(Header(file, tk, 24).AsSpan(20));
        var md = Child(file, track, "mdia");
        long scale = U32(Header(file, Child(file, md, "mdhd"), 20).AsSpan(12));
        Check(scale > 0 && scale <= 1000000);
        var edit = Child(file, Child(file, track, "edts"), "elst");
        Check(edit.Data == edit.Start + 8 && edit.End - edit.Start is 28 or 40);
        file.Position = edit.Start;
        byte[] original = new byte[(int)(edit.End - edit.Start)];
        file.ReadExactly(original);
        byte[] updated = (byte[])original.Clone();
        var e = updated.AsSpan();
        bool gap = updated.Length == 40;
        Check(U32(e[8..]) == 0 && U32(e[12..]) == (gap ? 2 : 1));
        int pos = gap ? 28 : 16;
        long delay = gap ? U32(e[16..]) : 0;
        if (gap) Check(!video && U32(e[20..]) == uint.MaxValue && U32(e[24..]) == 65536);
        long media = U32(e[(pos + 4)..]);
        // FFmpeg redondea el retardo inicial y la duración de audio por
        // separado en elst, pero redondea su suma en tkhd. Esto puede dar
        // una diferencia de un tick (1 ms con la escala habitual de OBS).
        long presented = U32(e[pos..]) + delay;
        Check(media <= int.MaxValue && U32(e[(pos + 8)..]) == 65536 && Math.Abs(presented - old) <= 1);
        decimal shift = (decimal)dropFrames / fps;
        long newDuration = video ? desired : Math.Min(desired, (long)Math.Round(presented - shift * movieScale));
        Check(newDuration > 0 && newDuration <= old);
        long newDelay = Math.Max(0, (long)Math.Round(delay - shift * movieScale));
        if (gap && newDelay == 0)
        {
            // Si el recorte consumió toda la espera del audio, quitar la edición
            // vacía y dejar una caja libre para mantener todos los offsets.
            Put(e, 28);
            Put(e[12..], 1);
            Put(e[28..], 12);
            "free"u8.CopyTo(e[32..]);
            e[36..].Clear();
            pos = 16;
        }
        else if (gap) Put(e[16..], newDelay);
        long advance = Math.Max(0, (long)Math.Round((shift - (decimal)delay / movieScale) * scale));
        Check(media + advance <= int.MaxValue && newDuration > newDelay);
        Put(e[pos..], newDuration - newDelay);
        Put(e[(pos + 4)..], media + advance);
        Put(e[(pos + 8)..], 65536);
        changes.Add(new Patch(edit.Start, original, updated));
        SetDuration(changes, tk.Data + 20, old, newDuration);
    }

    static List<Patch> Plan(FileStream file, int seconds, int fps)
    {
        Box movie = Child(file, new Box("", 0, 0, file.Length), "moov");
        var mvhd = Child(file, movie, "mvhd");
        var head = Header(file, mvhd, 20);
        long scale = U32(head.AsSpan(12)), old = U32(head.AsSpan(16));
        Check(scale >= fps && scale <= 1000000);
        long desired = seconds * scale;
        if (old <= desired) return [];
        Check(old - desired <= 2 * scale);
        var tracks = Children(file, movie).Where(b => b.Type == "trak").ToList();
        Check(tracks.Count is >= 2 and <= 7);
        string Kind(Box b) => System.Text.Encoding.ASCII.GetString(
            Header(file, Child(file, Child(file, b, "mdia"), "hdlr"), 12), 8, 4);
        var video = tracks.Single(t => Kind(t) == "vide");
        var audio = tracks.Where(t => Kind(t) == "soun").ToArray();
        Check(audio.Length == tracks.Count - 1);
        long videoTicks = U32(Header(file, Child(file, video, "tkhd"), 24).AsSpan(20));
        if (videoTicks < desired) return [];
        // Recuperar el número entero de fotogramas del exceso. Los tiempos de
        // película se redondean a milisegundos y no son múltiplos de 1/fps.
        long dropFrames = ((videoTicks - desired) * fps + scale / 2) / scale;
        Check(dropFrames >= 0 && dropFrames <= fps + 3);
        List<Patch> changes = [];
        AdjustTrack(file, video, scale, desired, fps, dropFrames, true, changes);
        foreach (var track in audio) AdjustTrack(file, track, scale, desired, fps, dropFrames, false, changes);
        SetDuration(changes, mvhd.Data + 16, old, desired);
        return changes;
    }

    public static void LimitNewClip(string path, int seconds, int fps)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            // Ninguna escritura hasta haber validado todas las pistas.
            List<Patch> plan = Plan(file, seconds, fps);
            if (plan.Count == 0) return;
            try
            {
                foreach (var patch in plan) { file.Position = patch.Offset; file.Write(patch.Updated); }
                file.Flush();
            }
            catch (IOException)
            {
                foreach (var patch in plan) { file.Position = patch.Offset; file.Write(patch.Original); }
                file.Flush();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or InvalidOperationException or OverflowException)
        {
            // Índice no compatible o archivo bloqueado. Conservar el margen original.
            Console.Error.WriteLine("No se pudo ajustar el margen del clip. " + ex.Message);
        }
    }
}
