using System;
using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Racha.Media.Native;

namespace Racha.Media;

internal static unsafe class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        Format* input = null;
        nint options = 0;
        Packet* packet = null;
        try
        {
            if (!(args is ["thumb" or "strip", _, _] or ["trim", _, _, _, _])) return 2;
            string source = Path.GetFullPath(args[1]);
            bool strip = args[0] == "strip";
            string target = strip ? "" : Path.GetFullPath(args[2]);
            if (!strip && (File.Exists(target) || !target.EndsWith(".part", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("El destino provisional no es válido.");
            if (!File.Exists(source)) throw new FileNotFoundException("No se encuentra el clip original.");
            using var self = Process.GetCurrentProcess();
            self.PriorityClass = args[0] == "trim" ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.Idle;
            Init();
            Check(av_dict_set(&options, "protocol_whitelist", "file", 0), "No se pudo restringir la lectura a archivos locales");
            nint mov = av_find_input_format("mov");
            if (mov == 0) throw new DllNotFoundException();
            Check(avformat_open_input(&input, source, mov, &options), "No se pudo abrir el MP4");
            if (input->Count == 0 || input->Count > 32) throw new InvalidDataException("El número de pistas no es válido.");
            int video = -1;
            for (int i = 0; i < input->Count; i++)
            {
                var st = input->Streams[i];
                if (st->TimeBase.Num <= 0 || st->TimeBase.Den <= 0) throw new InvalidDataException("Tiempos de pista no válidos.");
                if (video < 0 && st->Parameters->Type == Video && (st->Disposition & 0x400) == 0) video = i;
            }
            if (video < 0) throw new InvalidDataException("Falta la pista de vídeo.");
            packet = av_packet_alloc();
            if (packet == null) throw new OutOfMemoryException();
            if (strip)
            {
                if (!int.TryParse(args[2], out int count) || count is < 1 or > 14) return 2;
                Thumbnail(input, video, packet, target, count);
            }
            else if (args[0] == "thumb") Thumbnail(input, video, packet, target);
            else Cut(input, video, packet, target, double.Parse(args[3], CultureInfo.InvariantCulture), double.Parse(args[4], CultureInfo.InvariantCulture));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
                ? "Este editor necesita las bibliotecas de FFmpeg 8 de OBS Studio de 64 bits en Archivos de programa."
                : ex.Message);
            return 1;
        }
        finally
        {
            if (input != null) avformat_close_input(&input);
            if (packet != null) av_packet_free(&packet);
            if (options != 0) av_dict_free(&options);
        }
    }

    private static void Cut(Format* src, int video, Packet* packet, string target, double start, double end)
    {
        if (!double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end <= start)
            throw new ArgumentOutOfRangeException(nameof(start));
        Format* dest = null;
        nint options = 0;
        try
        {
            Check(avformat_alloc_output_context2(&dest, 0, "mp4", target), "No se pudo crear el contenedor MP4");
            int[] map = new int[src->Count];
            long[] first = new long[src->Count], last = new long[src->Count];
            Array.Fill(map, -1);
            for (int i = 0; i < src->Count; i++)
            {
                AVStream* from = src->Streams[i];
                if (i != video && from->Parameters->Type != Audio) continue;
                AVStream* to = avformat_new_stream(dest, 0);
                if (to == null) throw new OutOfMemoryException();
                Check(avcodec_parameters_copy(to->Parameters, from->Parameters), "No se pudo copiar la pista");
                to->Parameters->CodecTag = 0;
                to->TimeBase = from->TimeBase;
                to->Rate = from->Rate;
                to->Aspect = from->Aspect;
                map[i] = to->Index;
                first[i] = from->TimeBase.Ticks(start);
                last[i] = from->TimeBase.Ticks(end);
            }
            if (first[video] > 0) Check(av_seek_frame(src, video, first[video], SeekBack), "No se pudo localizar el inicio");
            // Conservar los fotogramas de referencia previos con marcas negativas. La lista
            // de edición de cada pista indica a los reproductores dónde empezar a mostrarla.
            Check(av_opt_set_int((nint)dest, "avoid_negative_ts", 0, 0), "No se pudo fijar el inicio");
            Check(av_dict_set(&options, "use_editlist", "1", 0), "No se pudo fijar la lista de edición");
            Check(avio_open(&dest->IO, target, WriteOnly), "No se pudo crear el archivo temporal");
            Check(avformat_write_header(dest, &options), "No se pudo escribir la cabecera");
            bool key = false;
            while (true)
            {
                av_packet_unref(packet);
                int rc = av_read_frame(src, packet);
                if (rc == Eof) break;
                Check(rc, "Error de lectura del clip original");
                int i = packet->Index;
                if ((uint)i >= map.Length || map[i] < 0) continue;
                if (packet->Dts == long.MinValue || packet->Pts == long.MinValue)
                    throw new InvalidDataException("El MP4 no contiene marcas de tiempo completas.");
                if (packet->Dts >= last[i])
                {
                    if (packet->Dts >= last[i] + src->Streams[i]->TimeBase.Ticks(.25)) break;
                    continue;
                }
                if (i == video)
                {
                    if (!key && (packet->Flags & Key) == 0)
                        throw new InvalidDataException("No se encontró un fotograma clave al inicio del recorte.");
                    key = true;
                }
                else if (packet->Pts + packet->Duration <= first[i]) continue;
                packet->Index = map[i];
                packet->Dts -= first[i];
                packet->Pts -= first[i];
                packet->Position = -1;
                av_packet_rescale_ts(packet, src->Streams[i]->TimeBase, dest->Streams[map[i]]->TimeBase);
                Check(av_interleaved_write_frame(dest, packet), "Error al guardar el recorte. Comprueba el espacio disponible");
            }
            if (!key) throw new InvalidDataException("La selección no contiene vídeo.");
            Check(av_write_trailer(dest), "No se pudo completar el archivo MP4");
            Check(avio_closep(&dest->IO), "No se pudo cerrar el archivo MP4");
        }
        finally
        {
            if (options != 0) av_dict_free(&options);
            if (dest != null)
            {
                if (dest->IO != 0) avio_closep(&dest->IO);
                avformat_free_context(dest);
            }
        }
    }

    private static void Thumbnail(Format* src, int video, Packet* packet, string output, int count = 0)
    {
        AVStream* stream = src->Streams[video];
        nint decoder = avcodec_find_decoder(stream->Parameters->Id);
        if (decoder == 0) throw new InvalidDataException("Vídeo no compatible.");
        nint ctx = avcodec_alloc_context3(decoder);
        Frame* frame = av_frame_alloc();
        try
        {
            if (ctx == 0 || frame == null) throw new OutOfMemoryException();
            Check(avcodec_parameters_to_context(ctx, stream->Parameters), "Formato no compatible");
            Check(av_opt_set_int(ctx, "threads", 1, 0), "Error de configuración");
            Check(avcodec_open2(ctx, decoder, 0), "Error del decodificador");
            if (count > 0)
            {
                Filmstrip(src, video, packet, ctx, frame, count);
                return;
            }
            // Saltar a un fotograma clave cercano al segundo 1 para evitar decodificar el GOP entero.
            if (stream->Duration > stream->TimeBase.Ticks(1.1))
                av_seek_frame(src, video, stream->TimeBase.Ticks(1.0), SeekBack);
            FirstVisible(src, video, packet, ctx, frame);
            int height = ScaledHeight(frame, 384, 1024);
            var pixels = new byte[384 * 4 * height + 64];
            Scale(frame, pixels, 0, 384, height, 384 * 4);
            using var file = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
            WriteJpeg(pixels, 384, height, file);
        }
        finally
        {
            av_frame_free(&frame);
            avcodec_free_context(&ctx);
        }
    }

    private static void FirstVisible(Format* src, int video, Packet* packet, nint ctx, Frame* frame)
    {
        for (int attempt = 0; attempt < 2048; attempt++)
        {
            av_packet_unref(packet);
            int rc = av_read_frame(src, packet);
            bool eof = rc == Eof;
            if (!eof)
            {
                Check(rc, "Error de lectura de la miniatura");
                if (packet->Index != video) continue;
            }
            Check(avcodec_send_packet(ctx, eof ? null : packet), "Error de decodificación");
            while (true)
            {
                rc = avcodec_receive_frame(ctx, frame);
                if (rc == Again || rc == Eof) break;
                Check(rc, "Fotograma no válido");
                if (frame->Pts >= 0 || frame->Pts == long.MinValue) return;
                av_frame_unref(frame);
            }
            if (eof) break;
        }
        throw new InvalidDataException("No se encontró una miniatura para el vídeo.");
    }

    private static void Filmstrip(Format* src, int video, Packet* packet, nint ctx, Frame* frame, int count)
    {
        const int tile = 192;
        int width = tile * count, stride = width * 4, height = 0;
        byte[]? pixels = null;
        long length = src->Streams[video]->Duration, previous = long.MinValue;
        for (int i = 0; i < count; i++)
        {
            // Una búsqueda por celda. Dos celdas que caen dentro del mismo GOP
            // comparten su fotograma clave sin volver a decodificarlo.
            long time = length > 0 ? (long)(length * ((i + .5) / count)) : 0;
            bool found = av_seek_frame(src, video, time, SeekBack) >= 0;
            if (found)
            {
                found = false;
                for (int n = 0; n < 128; n++)
                {
                    av_packet_unref(packet);
                    if (av_read_frame(src, packet) < 0) break;
                    if (packet->Index != video) continue;
                    // Nunca mostrar las referencias anteriores a un recorte.
                    if ((packet->Flags & Key) != 0 && packet->Pts >= 0 &&
                        packet->Pts != previous && (length <= 0 || packet->Pts < length))
                    {
                        av_frame_unref(frame);
                        avcodec_flush_buffers(ctx);
                        if (avcodec_send_packet(ctx, packet) < 0) break;
                        int rc = avcodec_receive_frame(ctx, frame);
                        // Vaciar la cola de reordenación sin leer más vídeo.
                        if (rc == Again && avcodec_send_packet(ctx, null) >= 0)
                            rc = avcodec_receive_frame(ctx, frame);
                        found = rc >= 0;
                        if (found) previous = packet->Pts;
                    }
                    break;
                }
            }
            // Un recorte más corto que un GOP puede no tener ninguna clave
            // visible. En ese caso basta con llegar una vez al primer cuadro.
            if (!found && pixels == null && i == count - 1)
            {
                av_frame_unref(frame);
                avcodec_flush_buffers(ctx);
                Check(av_seek_frame(src, video, 0, SeekBack), "No se pudo localizar el inicio");
                FirstVisible(src, video, packet, ctx, frame);
                found = true;
            }
            if (found)
            {
                if (pixels == null)
                {
                    height = ScaledHeight(frame, tile, 384);
                    pixels = new byte[stride * height + 64];
                    Scale(frame, pixels, i * tile * 4, tile, height, stride);
                    for (int j = 0; j < i; j++) CopyTile(pixels, stride, height, tile, i, j);
                }
                else Scale(frame, pixels, i * tile * 4, tile, height, stride);
            }
            else if (pixels != null) CopyTile(pixels, stride, height, tile, i - 1, i);
        }
        if (pixels == null) throw new InvalidDataException("No se pudo generar la tira de vídeo.");
        using var buffer = new MemoryStream();
        WriteJpeg(pixels, width, height, buffer);
        using var output = Console.OpenStandardOutput();
        buffer.WriteTo(output);
    }

    private static void CopyTile(byte[] pixels, int stride, int height, int tile, int from, int to)
    {
        int bytes = tile * 4;
        for (int row = 0; row < height; row++)
            Buffer.BlockCopy(pixels, row * stride + from * bytes, pixels, row * stride + to * bytes, bytes);
    }

    private static int ScaledHeight(Frame* frame, int width, int limit)
    {
        if (frame->Width is < 1 or > 16384 || frame->Height is < 1 or > 16384) throw new InvalidDataException("Tamaño de imagen no válido.");
        return Math.Clamp((int)Math.Round(width * (double)frame->Height / frame->Width), 1, limit);
    }

    private static void Scale(Frame* frame, byte[] pixels, int offset, int w, int h, int stride)
    {
        nint scaler = sws_getContext(frame->Width, frame->Height, frame->Format, w, h, av_get_pix_fmt("bgra"), 2, 0, 0, 0);
        if (scaler == 0) throw new InvalidDataException("No se pudo convertir el fotograma.");
        try
        {
            fixed (byte* buffer = pixels)
            {
                byte** dest = stackalloc byte*[4] { buffer + offset, null, null, null };
                int* lines = stackalloc int[4] { stride, 0, 0, 0 };
                if (sws_scale(scaler, frame->Data, frame->Stride, 0, frame->Height, dest, lines) != h)
                    throw new InvalidDataException("No se pudo redimensionar el fotograma.");
            }
        }
        finally { sws_freeContext(scaler); }
    }

    private static void WriteJpeg(byte[] pixels, int w, int h, Stream output)
    {
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
        var encoder = new JpegBitmapEncoder { QualityLevel = 82 };
        encoder.Frames.Add(BitmapFrame.Create(image));
        encoder.Save(output);
    }
}
