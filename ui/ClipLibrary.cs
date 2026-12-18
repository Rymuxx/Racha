using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Racha;

/// <summary>Etiquetas locales por ruta absoluta. No modifica ni abre los vídeos.</summary>
internal static class ClipLibrary
{
    internal const string Unknown = "Sin clasificar";
    private static readonly object Gate = new();
    private static Catalog? current;
    private const RegexOptions Flags = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking;
    private static readonly Regex TrimSuffix = new(@" · Recorte(?: [0-9]+)?$", Flags);
    private static readonly Regex DateSuffix = new(@"[ _·–-]+[0-9]{4}[-_.][0-9]{2}[-_.][0-9]{2}\b", Flags);
    private static readonly Regex Space = new(@"[\s\p{Cc}]+", Flags);

    private sealed class Catalog(string? scope)
    {
        internal readonly string? Scope = scope;
        internal readonly string Location = Path.Combine(Paths.Root, "biblioteca.json");
        internal Dictionary<string,string> Labels = new(StringComparer.OrdinalIgnoreCase);
        internal bool Malformed;
    }

    // Racha tiene una sola instancia. La vista y el guardado sí pueden usar hilos distintos.
    // Evitamos consultar el directorio, el vídeo y el JSON en cada tarjeta de la biblioteca.
    private static Catalog Open()
    {
        if (current != null && current.Scope == Paths.Probe) return current;
        var catalog = new Catalog(Paths.Probe);
        try
        {
            using var input = File.OpenRead(catalog.Location);
            var data = JsonSerializer.Deserialize<Dictionary<string,string>>(input);
            if (data == null) throw new JsonException();
            foreach (var (key, game) in data)
                catalog.Labels[key] = Normalize(game);
        }
        catch (FileNotFoundException) { }
        catch (JsonException) { catalog.Malformed = true; }
        return current = catalog;
    }

    internal static string Normalize(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return Unknown;
        string label = Space.Replace(name, " ").Trim();
        if (label.Length == 0 || label.Equals(Unknown, StringComparison.OrdinalIgnoreCase))
            return Unknown;
        if (label.Equals("LoL", StringComparison.OrdinalIgnoreCase))
            return "League of Legends";
        if (label.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            label = GameDetector.DisplayName(label);
        if (label.Length == 0) return Unknown;
        try { return label.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return Unknown; }
    }

    internal static string Game(FileInfo file)
    {
        lock (Gate)
        {
            Dictionary<string,string>? labels = null;
            try { labels = Open().Labels; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            if (labels != null && labels.TryGetValue(file.FullName, out var saved)) return saved;

            // Los recortes antiguos se guardaban junto al original con un sufijo numerado.
            string stem = Path.GetFileNameWithoutExtension(file.Name);
            while (TrimSuffix.Match(stem) is { Success: true } match)
            {
                stem = stem[..match.Index];
                if (labels != null && labels.TryGetValue(Path.Combine(file.DirectoryName!, stem + ".mp4"), out var source))
                    return source;
            }
            return Guess(stem);
        }
    }

    private static string Guess(string stem)
    {
        // Las capturas antiguas con solo fecha e identificador no identifican un juego.
        if (stem.StartsWith("Racha ", StringComparison.OrdinalIgnoreCase))
        {
            stem = stem[6..].TrimStart(' ', '·', '-');
            if (stem.Length == 0 || char.IsDigit(stem[0])) return Unknown;
        }
        var date = DateSuffix.Match(stem);
        if (date.Success) stem = stem[..date.Index];
        stem = stem.Trim();
        if (stem.Equals("LoL", StringComparison.OrdinalIgnoreCase)) return "League of Legends";
        if (stem.Length == 0) return Unknown;
        string exe = stem.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? stem : stem + ".exe";
        return GameDetector.IsGame(exe, "", [], []) ? GameDetector.DisplayName(exe) : Unknown;
    }

    // Una etiqueta explícita «Sin clasificar» también prevalece sobre las inferencias.
    internal static void SetGame(FileInfo file, string game) => Change(file.FullName, Normalize(game));
    internal static void Forget(FileInfo file) => Change(file.FullName, null);

    private static void Change(string key, string? game)
    {
        lock (Gate)
        {
            var catalog = Open();
            catalog.Labels.TryGetValue(key, out var previous);
            if (previous == game) return;
            var updated = new Dictionary<string,string>(catalog.Labels, StringComparer.OrdinalIgnoreCase);
            if (game == null) updated.Remove(key);
            else updated[key] = game;

            string path = catalog.Location;
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(stream, updated);
                    stream.Flush(flushToDisk: true);
                }
                // Si el JSON anterior estaba dañado, se conserva íntegro para poder recuperarlo.
                if (catalog.Malformed)
                    File.Replace(temp, path, path + "." + Guid.NewGuid().ToString("N") + ".bak");
                else
                    File.Move(temp, path, overwrite: true);
                catalog.Labels = updated;
                catalog.Malformed = false;
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
