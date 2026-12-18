using System;
using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Racha;

internal static class MediaTools
{
    // Serializar las miniaturas evita lanzar una granja de decodificadores al abrir la biblioteca.
    private static readonly SemaphoreSlim Thumbnails = new(1, 1);
    public static Task<double> DurationAsync(string path) => Task.Run(() => Mp4Timing.Read(path));

    // Una sola tira JPEG por apertura. Viaja por la salida estándar del auxiliar,
    // sin crear archivos en la biblioteca, en la carpeta temporal ni en la caché.
    public static async Task<byte[]> TimelineAsync(string path, int count, CancellationToken token)
    {
        if (count is < 1 or > 14) throw new ArgumentOutOfRangeException(nameof(count));
        path = Path.GetFullPath(path);
        await Thumbnails.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var sheet = new MemoryStream();
            await RunAsync(["strip", path, count.ToString(CultureInfo.InvariantCulture)], token, sheet).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return sheet.ToArray();
        }
        finally { Thumbnails.Release(); }
    }

    public static async Task ThumbnailAsync(string path, string destinationJpg, CancellationToken token)
    {
        path = Path.GetFullPath(path);
        string dest = Path.GetFullPath(destinationJpg);
        if (!Path.GetExtension(dest).Equals(".jpg", StringComparison.OrdinalIgnoreCase) &&
            !Path.GetExtension(dest).Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("La miniatura debe tener extensión .jpg.");
        string folder = Path.GetDirectoryName(dest)!;
        Directory.CreateDirectory(folder);
        string temp = TempName(folder);
        await Thumbnails.WaitAsync(token).ConfigureAwait(false);
        try
        {
            await RunAsync(["thumb", path, temp], token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temp, dest, true);
        }
        finally
        {
            Thumbnails.Release();
            RemoveTemp(temp);
        }
    }

    public static async Task<string> TrimAsync(string path, double start, double end, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        path = Path.GetFullPath(path);
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start)
            throw new ArgumentException("Elige un inicio y un final válidos.");
        double total = await DurationAsync(path).ConfigureAwait(false);
        if (start >= total || end > total + 0.25)
            throw new ArgumentException("El intervalo queda fuera del clip.");
        end = Math.Min(end, total);
        string folder = Path.GetDirectoryName(path)!;
        string stem = Path.GetFileNameWithoutExtension(path) + " · Recorte";
        token.ThrowIfCancellationRequested();
        string staging = Path.TrimEndingDirectorySeparator(Path.GetFullPath(RachaStaging.ForFolder(folder)));
        if (staging.Equals(folder, StringComparison.OrdinalIgnoreCase))
            throw new IOException("No hay una carpeta de trabajo separada para el recorte.");
        string temp = TempName(staging);
        bool validated = false, keep = false;
        try
        {
            await RunAsync(["trim", path, temp, start.ToString("R", CultureInfo.InvariantCulture),
                end.ToString("R", CultureInfo.InvariantCulture)], token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            Mp4Timing.LimitEnd(temp, end - start);
            double actual = Mp4Timing.Read(temp);
            if (Math.Abs(actual - (end - start)) > 0.25)
                throw new InvalidDataException("La duración del recorte no coincide con la selección.");
            validated = true;
            for (int n = 1; ; n++)
            {
                string dest = Path.Combine(folder, stem + (n == 1 ? "" : $" {n}") + ".mp4");
                token.ThrowIfCancellationRequested();
                if (File.Exists(dest) || Directory.Exists(dest)) continue;
                // Sin COPY_ALLOWED ni REPLACE_EXISTING. En el mismo volumen el MP4
                // aparece completo en un solo cambio de nombre, incluso con puntos de montaje.
                if (MoveFileExW(temp, dest, 0)) return dest;
                int error = Marshal.GetLastWin32Error();
                if (error is 80 or 183) continue; // Otro proceso eligió el mismo nombre.
                if (error != 17) throw new IOException(new Win32Exception(error).Message);
                if (await CopyNewAsync(temp, dest, token).ConfigureAwait(false)) return dest;
            }
        }
        catch (Exception ex) when (validated && ex is IOException or UnauthorizedAccessException)
        {
            // Si el destino se quedó sin espacio o dejó de estar disponible,
            // conservar el recorte ya validado con una extensión reproducible.
            string recovery = Path.Combine(staging, $"Racha - Recorte {Guid.NewGuid():N}.mp4");
            if (!MoveFileExW(temp, recovery, 0)) recovery = temp;
            keep = true;
            throw new IOException($"No se pudo guardar junto al original. {ex.Message} El recorte se conserva en {recovery}", ex);
        }
        finally { if (!keep) RemoveTemp(temp); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool MoveFileExW(string source, string destination, uint flags);

    // Solo entre volúmenes distintos. Crear exclusivamente el nombre definitivo
    // y retirar solo el archivo que abrimos nosotros si se interrumpe la copia.
    private static async Task<bool> CopyNewAsync(string source, string dest, CancellationToken token)
    {
        const int buffer = 131072;
        const FileOptions options = FileOptions.Asynchronous | FileOptions.SequentialScan;
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, buffer, options);
        FileStream output;
        try { output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer, options); }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 80 or 183) { return false; }
        try
        {
            await using (output.ConfigureAwait(false))
            {
                await input.CopyToAsync(output, buffer, token).ConfigureAwait(false);
                await output.FlushAsync(token).ConfigureAwait(false);
                if (output.Length != input.Length) throw new IOException("La copia del recorte quedó incompleta.");
                token.ThrowIfCancellationRequested();
            }
            return true;
        }
        catch { RemoveTemp(dest); throw; }
    }

    private static string TempName(string folder) => Path.Combine(folder, $".racha-{Guid.NewGuid():N}.part");
    private static void RemoveTemp(string temp) { try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static async Task RunAsync(string[] args, CancellationToken token, Stream? output = null)
    {
        token.ThrowIfCancellationRequested();
        string exe = Path.Combine(Paths.Components, "Racha.Media.exe");
        if (!File.Exists(exe))
            throw new FileNotFoundException("Falta Racha.Media.exe. Reinicia Racha para recuperar el componente.");
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Path.GetDirectoryName(exe)!,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardError = true, StandardErrorEncoding = Encoding.UTF8,
            RedirectStandardOutput = output != null
        };
        foreach (string value in args) start.ArgumentList.Add(value);
        using var child = Process.Start(start) ?? throw new IOException("No se pudo iniciar el lector de clips.");
        Task<string> errors = child.StandardError.ReadToEndAsync();
        Task copy = output == null ? Task.CompletedTask : child.StandardOutput.BaseStream.CopyToAsync(output);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(args[0] == "trim" ? 600 : 25));
        try
        {
            await child.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            await copy.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!child.HasExited) child.Kill(); } catch (InvalidOperationException) { }
            await child.WaitForExitAsync().ConfigureAwait(false);
            try { await copy.ConfigureAwait(false); } catch (IOException) { }
            token.ThrowIfCancellationRequested();
            throw new TimeoutException("Se agotó el tiempo de procesamiento del clip.");
        }
        string message = (await errors.ConfigureAwait(false)).Trim();
        if (child.ExitCode != 0)
            throw new IOException(message.Length is > 0 and < 1024 ? message :
                "No se pudo procesar el clip. Comprueba el formato MP4 y la instalación de OBS Studio.");
    }
}

// Lectura del índice de un MP4 sin iniciar procesos ni decodificar vídeo.
internal static class Mp4Timing
{
    internal static double Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var moov = Find(file, 0, file.Length, 0x6d6f6f76);  // moov
        var mvhd = Find(file, moov.Data, moov.End, 0x6d766864); // mvhd
        long data = mvhd.Data;
        bool wide = Version(file, data);
        file.Position = data + (wide ? 20 : 12);
        if (file.Position + (wide ? 12 : 8) > mvhd.End) throw BadFile();
        uint scale = U32(file);
        ulong ticks = wide ? U64(file) : U32(file);
        if (scale == 0 || ticks == 0 || ticks == (wide ? ulong.MaxValue : uint.MaxValue)) throw BadFile();
        return (double)ticks / scale;
    }

    // Los fotogramas B pueden necesitar una referencia posterior al final seleccionado.
    // Limitar la reproducción en los índices del MP4 nuevo, sin eliminar esa referencia
    // ni decodificar el vídeo. El contenido original nunca se abre en modo escritura.
    internal static void LimitEnd(string temp, double seconds)
    {
        if (!temp.EndsWith(".part", StringComparison.Ordinal)) throw BadFile();
        using var file = new FileStream(temp, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var moov = Find(file, 0, file.Length, 0x6d6f6f76);  // moov
        var mvhd = Find(file, moov.Data, moov.End, 0x6d766864); // mvhd
        bool wide = Version(file, mvhd.Data);
        file.Position = mvhd.Data + (wide ? 20 : 12);
        uint scale = U32(file);
        ulong ticks = checked((ulong)Math.Max(1, Math.Round(seconds * scale)));
        LimitField(file, file.Position, wide, ticks);

        for (long cursor = moov.Data; cursor < moov.End;)
        {
            var track = Find(file, cursor, moov.End, 0x7472616b, false);  // trak
            if (track.End == 0) break;
            cursor = track.End;
            var header = Find(file, track.Data, track.End, 0x746b6864); // tkhd
            bool trackWide = Version(file, header.Data);
            LimitField(file, header.Data + (trackWide ? 28 : 20), trackWide, ticks);
            var edits = Find(file, track.Data, track.End, 0x65647473); // edts
            var list = Find(file, edits.Data, edits.End, 0x656c7374); // elst
            bool editWide = Version(file, list.Data);
            file.Position = list.Data + 4;
            uint count = U32(file);
            int entrySize = editWide ? 20 : 12;
            if (count is 0 or > 16 || file.Position + count * entrySize > list.End) throw BadFile();
            ulong remaining = ticks;
            for (int n = 0; n < count; n++)
            {
                long offset = list.Data + 8 + n * entrySize;
                remaining -= LimitField(file, offset, editWide, remaining);
            }
        }
    }

    private static ulong LimitField(Stream stream, long pos, bool wide, ulong limit)
    {
        stream.Position = pos;
        ulong value = wide ? U64(stream) : U32(stream);
        if (value <= limit) return value;
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(bytes, limit);
        stream.Position = pos;
        stream.Write(wide ? bytes : bytes[4..]);
        return limit;
    }

    private static InvalidDataException BadFile() => new("El archivo MP4 está incompleto o no tiene un índice válido.");
    private static uint U32(Stream f) { Span<byte> b = stackalloc byte[4]; f.ReadExactly(b); return BinaryPrimitives.ReadUInt32BigEndian(b); }
    private static ulong U64(Stream f) { Span<byte> b = stackalloc byte[8]; f.ReadExactly(b); return BinaryPrimitives.ReadUInt64BigEndian(b); }
    private static bool Version(Stream f, long pos)
    {
        f.Position = pos;
        return f.ReadByte() switch { 0 => false, 1 => true, _ => throw BadFile() };
    }
    private static (long Data, long End) Find(Stream f, long pos, long limit, uint name, bool required = true)
    {
        for (int count = 0; count < 4096 && pos <= limit - 8; count++)
        {
            f.Position = pos;
            long len = U32(f);
            uint type = U32(f);
            if (len == 1) len = checked((long)U64(f));
            else if (len == 0) len = limit - pos;
            if (len < f.Position - pos || len > limit - pos) throw BadFile();
            if (type == name) return (f.Position, pos + len);
            pos += len;
        }
        if (required) throw BadFile();
        return default;
    }
}
