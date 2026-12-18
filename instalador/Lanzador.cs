// Lanzador de Racha. C# 5 y .NET Framework de Windows, sin instalador de .NET.
// Version.cs contiene AssemblyVersion, AssemblyFileVersion y Package.Hash.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Windows.Forms;

internal static class Lanzador
{
    const string Marker = ".racha-completo";
    static readonly Assembly Self = Assembly.GetExecutingAssembly();
    static readonly string Version = Self.GetName().Version.ToString(3);
    static volatile int progress;

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            bool tray = Array.IndexOf(args, "--bandeja") >= 0;
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (String.IsNullOrEmpty(local) || !Path.IsPathRooted(local))
                throw new IOException("Windows no proporcionó la carpeta local del usuario.");
            CheckDirectory(local, false);
            string root = Path.Combine(local, "Racha");
            CheckDirectory(root, true);
            string versions = Path.Combine(root, "versiones");
            CheckDirectory(versions, true);
            string target = Path.Combine(versions, Version + "-" + Package.Hash.Substring(0, 12));
            if (!Directory.Exists(target)) Prepare(versions, target, tray);
            Validate(target);

            var start = new ProcessStartInfo(Path.Combine(target, "Racha.exe"), tray ? "--bandeja" : "");
            start.UseShellExecute = false;
            start.WorkingDirectory = target;
            start.EnvironmentVariables["RACHA_ORIGIN"] = Path.GetFullPath(Self.Location);
            using (Process child = Process.Start(start))
                if (child == null) throw new IOException("Windows no pudo iniciar Racha.");
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show("No se pudo abrir Racha.\n\n" + ex.Message, "Racha",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    static void CheckDirectory(string path, bool create)
    {
        if (create && !Directory.Exists(path)) Directory.CreateDirectory(path);
        FileAttributes flags = File.GetAttributes(path);
        if ((flags & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
            throw new IOException("Racha necesita una carpeta local sin vínculos ni redirecciones.");
    }

    static void CheckFile(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("Se encontró un archivo no válido en la carpeta de Racha.");
    }

    static Stream OpenPackage()
    {
        Stream stream = Self.GetManifestResourceStream("Racha.zip");
        if (stream == null || !stream.CanSeek || stream.Length == 0)
            throw new InvalidDataException("No se encontró el paquete integrado de Racha.");
        return stream;
    }

    static void Prepare(string versions, string target, bool tray)
    {
        Exception error = null;
        var worker = new Thread(delegate()
        {
            try { Extract(versions, target); }
            catch (Exception ex) { error = ex; }
        });
        worker.Start();
        if (!tray && !worker.Join(1100)) ShowProgress(worker);
        worker.Join();
        if (error != null) throw error;
    }

    static void ShowProgress(Thread worker)
    {
        Application.EnableVisualStyles();
        using (var form = new Form())
        using (var timer = new System.Windows.Forms.Timer())
        {
            form.Text = "Racha";
            form.FormBorderStyle = FormBorderStyle.FixedDialog;
            form.ControlBox = false;
            form.StartPosition = FormStartPosition.CenterScreen;
            form.Width = 405;
            form.Height = 129;
            var text = new Label { Left = 20, Top = 17, Width = 352 };
            var bar = new ProgressBar { Left = 20, Top = 48, Width = 352, Height = 14 };
            form.Controls.Add(text);
            form.Controls.Add(bar);
            Action render = delegate {
                int value = Math.Min(100, progress);
                text.Text = "Preparando Racha " + Version + "…    " + value + " %";
                bar.Value = value;
            };
            render();
            timer.Interval = 120;
            timer.Tick += delegate { if (worker.IsAlive) render(); else form.Close(); };
            timer.Start();
            if (worker.IsAlive) form.ShowDialog();
        }
    }

    static void VerifyPackage(Stream zip, byte[] buffer)
    {
        using (var sha = new SHA256CryptoServiceProvider())
        {
            int read;
            while ((read = zip.Read(buffer, 0, buffer.Length)) != 0)
            {
                sha.TransformBlock(buffer, 0, read, buffer, 0);
                progress = (int)(zip.Position * 18L / zip.Length);
            }
            sha.TransformFinalBlock(buffer, 0, 0);
            string actual = BitConverter.ToString(sha.Hash).Replace("-", "");
            if (!String.Equals(Package.Hash, actual, StringComparison.Ordinal))
                throw new InvalidDataException("El paquete está incompleto o modificado. Vuelve a descargar Racha.");
        }
        zip.Position = 0;
    }

    static bool DeviceName(string name)
    {
        string stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL" ||
            stem == "CONIN$" || stem == "CONOUT$" || stem == "CLOCK$") return true;
        return stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
            "0123456789¹²³".IndexOf(stem[3]) >= 0;
    }

    // Mismo recorrido para la instalación y las aperturas siguientes. Solo
    // archivos ordinarios, sin rutas de dispositivo, enlaces ni flujos NTFS.
    static string Resolve(ZipArchiveEntry entry, string root, bool create, HashSet<string> directories,
        HashSet<string> names, out bool directory)
    {
        int attr = entry.ExternalAttributes;
        int unixType = (attr >> 16) & 0xF000;
        string rel = entry.FullName.Replace('/', '\\');
        directory = rel.EndsWith("\\", StringComparison.Ordinal);
        if (directory) rel = rel.Substring(0, rel.Length - 1);
        if ((attr & (int)FileAttributes.ReparsePoint) != 0 ||
            (unixType != 0 && unixType != 0x8000 && unixType != 0x4000) ||
            (directory && entry.Length != 0) || Path.IsPathRooted(rel) ||
            rel.Equals(Marker, StringComparison.OrdinalIgnoreCase) || !names.Add(rel))
            throw new InvalidDataException("Hay una entrada no válida en el paquete.");
        string[] parts = rel.Split('\\');
        string path = root;
        for (int i = 0; i < parts.Length; ++i)
        {
            string item = parts[i];
            if (item.Length == 0 || item.EndsWith(".") || item.EndsWith(" ") ||
                item.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || DeviceName(item))
                throw new InvalidDataException("Hay una ruta no válida en el paquete.");
            path = Path.GetFullPath(Path.Combine(path, item));
            if (!path.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Una ruta no pertenece al paquete de Racha.");
            if ((directory || i < parts.Length - 1) && directories.Add(path))
                CheckDirectory(path, create);
        }
        return path;
    }

    static void Extract(string versions, string target)
    {
        string temp = Path.Combine(versions, ".tmp-" + Guid.NewGuid().ToString("N"));
        bool own = false;
        try
        {
            byte[] buffer = new byte[131072];
            using (var source = OpenPackage())
            {
                VerifyPackage(source, buffer);
                if (Directory.Exists(temp) || File.Exists(temp)) throw new IOException("Vuelve a iniciar Racha.");
                CheckDirectory(temp, true);
                own = true;
                var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using (var zip = new ZipArchive(source, ZipArchiveMode.Read))
                using (var index = new BinaryWriter(new FileStream(Path.Combine(temp, Marker), FileMode.CreateNew, FileAccess.Write, FileShare.None)))
                {
                    long size = 0, written = 0;
                    foreach (var e in zip.Entries) size = checked(size + e.Length);
                    index.Write(Package.Hash);
                    index.Write(zip.Entries.Count);
                    foreach (var entry in zip.Entries)
                    {
                        bool directory;
                        string file = Resolve(entry, temp, true, directories, names, out directory);
                        if (directory) continue;
                        long remaining = entry.Length;
                        using (Stream input = entry.Open())
                        using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                            65536, FileOptions.SequentialScan))
                        {
                            int read;
                            while ((read = input.Read(buffer, 0, buffer.Length)) != 0)
                            {
                                remaining -= read;
                                if (remaining < 0) throw new InvalidDataException("Tamaño incorrecto en el paquete.");
                                output.Write(buffer, 0, read);
                                written += read;
                                progress = 18 + (int)(written * 80L / size);
                            }
                        }
                        if (remaining != 0) throw new InvalidDataException("El paquete está incompleto.");
                        index.Write(File.GetLastWriteTimeUtc(file).Ticks);
                    }
                    if (!names.Contains("Racha.exe") || !File.Exists(Path.Combine(temp, "Racha.exe")))
                        throw new InvalidDataException("El paquete no contiene Racha.exe.");
                }
            }
            // La publicación es atómica. Si dos aperturas coinciden, solo una
            // publica la carpeta y ambas comprueban la copia que quedó instalada.
            try { Directory.Move(temp, target); own = false; }
            catch (IOException) { if (!Directory.Exists(target)) throw; }
            progress = 100;
        }
        finally
        {
            if (own)
            {
                try { RemoveStaging(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    // Solo se llama para el directorio temporal creado en esta ejecución.
    // Nunca se recorre el directorio de versiones ni se sigue un vínculo.
    static void RemoveStaging(string path)
    {
        CheckDirectory(path, false);
        foreach (var file in Directory.GetFiles(path)) { CheckFile(file); File.Delete(file); }
        foreach (var dir in Directory.GetDirectories(path)) RemoveStaging(dir);
        Directory.Delete(path, false);
    }

    static bool SameBytes(ZipArchiveEntry entry, string path)
    {
        using (var sha = new SHA256CryptoServiceProvider())
        using (Stream input = entry.Open())
        using (Stream installed = File.OpenRead(path))
        {
            byte[] expected = sha.ComputeHash(input);
            byte[] actual = sha.ComputeHash(installed);
            for (int i = 0; i < actual.Length; ++i)
                if (actual[i] != expected[i]) return false;
            return true;
        }
    }

    static void Validate(string root)
    {
        CheckDirectory(root, false);
        string marker = Path.Combine(root, Marker);
        CheckFile(marker);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var source = OpenPackage())
        using (var zip = new ZipArchive(source, ZipArchiveMode.Read))
        using (var index = new BinaryReader(File.OpenRead(marker)))
        {
            if (index.BaseStream.Length != 69L + 8L * CountFiles(zip) ||
                index.ReadString() != Package.Hash || index.ReadInt32() != zip.Entries.Count) throw Damaged(root);
            foreach (var entry in zip.Entries)
            {
                bool directory;
                string file = Resolve(entry, root, false, directories, names, out directory);
                if (directory) continue;
                var info = new FileInfo(file);
                if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length != entry.Length)
                    throw Damaged(root);
                // Consultar el índice central cuesta mucho menos que descomprimir
                // el paquete entero. Si se tocó un archivo, comprobar sus bytes.
                long stamp = index.ReadInt64();
                if ((stamp != info.LastWriteTimeUtc.Ticks ||
                    (entry.FullName.Equals("Racha.exe", StringComparison.OrdinalIgnoreCase) && entry.Length <= 1048576)) &&
                    !SameBytes(entry, file)) throw Damaged(root);
            }
            if (!names.Contains("Racha.exe")) throw Damaged(root);
        }
    }

    static int CountFiles(ZipArchive zip)
    {
        int files = 0;
        foreach (var e in zip.Entries)
            if (!e.FullName.EndsWith("/") && !e.FullName.EndsWith("\\")) ++files;
        return files;
    }

    static Exception Damaged(string path)
    {
        return new InvalidDataException("La copia local está incompleta o modificada. Cierra Racha, cambia el nombre de esta carpeta y vuelve a abrir el programa.\n\n" + path);
    }
}
