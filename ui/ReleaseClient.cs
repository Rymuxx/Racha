using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Racha;

internal sealed record PortableRelease(Version Version, string Notes, long AssetId, long Size, string Hash);
internal sealed class UpdateProblem(string message) : Exception(message) { }

// El cliente solo conoce el repositorio de Racha. No usa enlaces, nombres de
// archivo ni comandos proporcionados por las notas de una publicación.
internal static class ReleaseClient
{
    const string Api = "https://api.github.com/repos/Rymuxx/Racha/releases/";
    const string Web = "https://github.com/Rymuxx/Racha/releases/download/";
    const string Asset = "Racha-Portable.exe";
    static readonly HttpClient Http = new(new SocketsHttpHandler {
        AllowAutoRedirect = false, UseCookies = false, ActivityHeadersPropagator = null,
        ConnectTimeout = TimeSpan.FromSeconds(10),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    }) { MaxResponseContentBufferSize = 1024 * 1024, Timeout = Timeout.InfiniteTimeSpan };

    static void CheckMode()
    {
#if QA
        throw new UpdateProblem("Las actualizaciones están desactivadas durante las pruebas.");
#else
        if (Paths.Probe != null) throw new UpdateProblem("Comprobación desactivada durante las pruebas.");
#endif
    }

    static HttpRequestMessage Request(Uri url, bool binary)
    {
        bool api = url.AbsoluteUri.StartsWith(Api, StringComparison.Ordinal);
        if (!api && (!binary || !SafeRedirect(url))) throw new UpdateProblem("Dirección de actualización no válida.");
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("Racha-Portable");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(binary ? "application/octet-stream" : "application/vnd.github+json"));
        if (api) request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
        return request;
    }

    static void CheckStatus(HttpStatusCode status)
    {
        if (status == HttpStatusCode.OK) return;
        throw new UpdateProblem((int)status switch {
            403 or 429 => "GitHub limitó las consultas. Vuelve a intentarlo más tarde.",
            404 => "No hay una publicación estable disponible para Racha.",
            _ => "No se pudo consultar la publicación en GitHub. Inténtalo más tarde."
        });
    }

    internal static async Task<PortableRelease?> LatestAsync(Version installed, CancellationToken stop)
    {
        CheckMode();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        var ct = limit.Token;
        using var request = Request(new Uri(Api + "latest"), false);
        using var result = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        CheckStatus(result.StatusCode);
        using var document = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
        return Parse(document.RootElement, installed);
    }

    internal static PortableRelease? Parse(JsonElement json, Version installed)
    {
        if (json.GetProperty("draft").GetBoolean() || json.GetProperty("prerelease").GetBoolean()) return null;
        string tag = json.GetProperty("tag_name").GetString() ?? "";
        if (tag.Length > 36 || !Regex.IsMatch(tag, @"\Av(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z")
            || !Version.TryParse(tag[1..], out var version) || version <= installed) return null;
        var assets = json.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == Asset).Take(2).ToArray();
        if (assets.Length != 1 || assets[0].GetProperty("state").GetString() != "uploaded")
            throw new UpdateProblem("La publicación no contiene una copia portátil completa de Racha.");
        var file = assets[0];
        long id = file.GetProperty("id").GetInt64(), size = file.GetProperty("size").GetInt64();
        if (id <= 0 || size is <= 0 or > 2147483648L) throw new UpdateProblem("El tamaño del archivo no es válido.");
        // Confirmar también el repositorio, la etiqueta y el nombre del archivo.
        // Las peticiones se construyen localmente, nunca a partir de estos enlaces.
        if (file.GetProperty("url").GetString() != AssetUrl(id) ||
            file.GetProperty("browser_download_url").GetString() != Web + tag + "/" + Asset)
            throw new UpdateProblem("La publicación no pertenece a la versión esperada de Rymuxx/Racha.");
        if (!file.TryGetProperty("digest", out var d) || d.GetString() is not string digest ||
            !Regex.IsMatch(digest, @"\Asha256:[a-fA-F0-9]{64}\z"))
            throw new UpdateProblem("GitHub no ha proporcionado el SHA-256 necesario para comprobar esta versión.");
        string notes = json.TryGetProperty("body", out var body) ? body.GetString()?.Trim() ?? "" : "";
        if (notes.Length > 6000) notes = notes[..6000] + "…";
        notes = Regex.Replace(notes, @"[\u202a-\u202e\u2066-\u2069]", "");
        return new(version, notes, id, size, digest[7..].ToLowerInvariant());
    }

    static string AssetUrl(long id) => Api + "assets/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // GitHub puede responder 200 directamente o enviar a su CDN de Releases.
    // Se sigue un único 302 HTTPS a ese nombre exacto. No se siguen cadenas.
    internal static bool SafeRedirect(Uri destination) =>
        destination.IsAbsoluteUri && destination.Scheme == Uri.UriSchemeHttps && destination.IsDefaultPort &&
        destination.UserInfo.Length == 0 && destination.Fragment.Length == 0 &&
        destination.IdnHost == "release-assets.githubusercontent.com" &&
        destination.AbsolutePath.StartsWith("/github-production-release-asset/", StringComparison.Ordinal);

    static async Task<HttpResponseMessage> AssetResponse(long id, CancellationToken ct)
    {
        using var request = Request(new Uri(AssetUrl(id)), true);
        var result = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (result.StatusCode == HttpStatusCode.OK) return result;
        Uri destination;
        using (result)
        {
            if (result.StatusCode != HttpStatusCode.Found) CheckStatus(result.StatusCode);
            if (result.Headers.Location is not Uri next || !SafeRedirect(next))
                throw new UpdateProblem("La descarga no procede del servidor de GitHub Releases.");
            destination = next;
        }
        using var redirect = Request(destination, true);
        result = await Http.SendAsync(redirect, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (result.StatusCode == HttpStatusCode.OK) return result;
        using (result) throw new UpdateProblem("GitHub no pudo servir el archivo de la publicación.");
    }

    internal static async Task<string> StageAsync(PortableRelease release, Version installed,
        string target, IProgress<int> progress, CancellationToken stop)
    {
        CheckMode();
        // La oferta puede llevar horas visible. Si se retiró o sustituyó una
        // publicación tras mostrarla, pedir una nueva comprobación y aceptación.
        var current = await LatestAsync(installed, stop).ConfigureAwait(false);
        if (current == null || current.Version != release.Version || current.AssetId != release.AssetId ||
            current.Size != release.Size || current.Hash != release.Hash)
            throw new UpdateProblem("La publicación ha cambiado. Pulsa Buscar para revisar la nueva versión.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromMinutes(20));
        var ct = limit.Token;
        using var result = await AssetResponse(release.AssetId, ct).ConfigureAwait(false);
        if (result.Content.Headers.ContentLength is long length && length != release.Size)
            throw new UpdateProblem("El tamaño de la descarga no coincide con la publicación.");
        using var input = await result.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        string staged = Path.Combine(Path.GetDirectoryName(target)!, $".racha-update-{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            await using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            created = true;
            await CopyAssetAsync(input, output, release, progress, ct).ConfigureAwait(false);
            await output.FlushAsync(ct).ConfigureAwait(false);
            return staged;
        }
        catch
        {
            if (created) Discard(staged);
            throw;
        }
    }

    internal static async Task CopyAssetAsync(Stream input, Stream output, PortableRelease release,
        IProgress<int> progress, CancellationToken ct)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = new byte[131072];
        long total = 0;
        int last = -1;
        while (true)
        {
            int count = await input.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (count == 0) break;
            total += count;
            if (total > release.Size) throw new UpdateProblem("La descarga supera el tamaño esperado.");
            sha.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            int percent = (int)(100 * total / release.Size);
            if (percent > last) progress.Report(last = percent);
        }
        if (total != release.Size || !CryptographicOperations.FixedTimeEquals(sha.GetHashAndReset(), Convert.FromHexString(release.Hash)))
            throw new UpdateProblem("La descarga no coincide con el SHA-256 de GitHub. Se ha descartado.");
    }

    internal static async Task ReplaceVerifiedAsync(string staged, string target, string backup,
        string hash, CancellationToken stop, Action launch)
    {
        var digest = Convert.FromHexString(hash);
        async Task Verify(FileStream file)
        {
            var actual = await SHA256.HashDataAsync(file, stop);
            if (!CryptographicOperations.FixedTimeEquals(actual, digest))
                throw new UpdateProblem("El archivo cambió tras la descarga.");
        }
        FileStream OpenLocked(string path) => new(path, FileMode.Open, FileAccess.Read,
            FileShare.Read, 131072, FileOptions.Asynchronous | FileOptions.SequentialScan);
        // ReplaceFileW necesita abrir el archivo de reemplazo en escritura.
        // Cerrar el lector antes de sustituir y volver a validar bajo bloqueo hasta el arranque.
        await using (var download = OpenLocked(staged)) await Verify(download);
        stop.ThrowIfCancellationRequested();
        File.Replace(staged, target, backup);
        try
        {
            await using var installed = OpenLocked(target);
            await Verify(installed);
            stop.ThrowIfCancellationRequested();
            launch();
        }
        catch
        {
            File.Replace(backup, target, null);
            throw;
        }
    }

    internal static void Discard(string file)
    {
        try { File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
