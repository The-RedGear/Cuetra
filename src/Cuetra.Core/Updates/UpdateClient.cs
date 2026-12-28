using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cuetra.Core.Updates;

/// <summary>Where Cuetra looks for releases. Tests point this at a local fake of the GitHub Releases API.</summary>
public sealed record UpdateSource(string ReleasesApi, string DownloadPrefix, string ReleasesPage, string AssetName = UpdateSource.Asset)
{
    public const string Repository = "The-RedGear/Cuetra";
    /// <summary>The file a release must carry for Cuetra to install it. tools\release.ps1 makes it.</summary>
    public const string Asset = "Cuetra-Windows-x64.zip";

    public static UpdateSource GitHub { get; } = new(
        $"https://api.github.com/repos/{Repository}/releases?per_page=100",
        $"https://github.com/{Repository}/releases/download/",
        $"https://github.com/{Repository}/releases");
}

/// <summary>The update file of a release: where it is, how big, and the SHA-256 GitHub lists for it.</summary>
public sealed record ReleaseAsset(string Url, long Size, string Sha256);

/// <summary>What a check found. Asset is null when the newest release has nothing Cuetra can verify and install.</summary>
public sealed record UpdateCheckResult(string Current, string? Version, bool Available, string Notes, DateTimeOffset? PublishedAt, ReleaseAsset? Asset, string Message)
{
    public bool CanInstall => Available && Asset is not null;
}

/// <summary>A check or download that did not work. The message is written for the streamer.</summary>
public sealed class UpdateException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Reads GitHub Releases and downloads an update file, checking its size and SHA-256 as it comes in.
/// Drafts are ignored. Alpha and beta tags must be GitHub prereleases; a full release must not.
/// The chosen channel decides what is offered: alpha sees alpha, beta and release; beta sees beta
/// and release; release sees only a full release. When no channel is given, the stage of the
/// installed version is used. No sign-in: the releases must be public.
/// </summary>
public sealed class UpdateClient(HttpClient http, UpdateSource source)
{
    /// <summary>Largest update file Cuetra will download.</summary>
    public const long MaxDownload = 1024L * 1024 * 1024;

    public UpdateSource Source => source;

    public Task<UpdateCheckResult> CheckAsync(string current, CancellationToken ct = default)
    {
        if (!ReleaseVersion.TryParse(current, out var installed)) installed = default;
        return CheckAsync(current, installed.Channel, ct);
    }

    public async Task<UpdateCheckResult> CheckAsync(string current, ReleaseChannel wanted, CancellationToken ct = default)
    {
        if (!ReleaseVersion.TryParse(current, out var installed)) installed = default;
        var channel = AppVersion.NameOf(wanted);
        using var request = new HttpRequestMessage(HttpMethod.Get, source.ReleasesApi);
        request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.TryAddWithoutValidation("User-Agent", $"Cuetra/{current}");
        string body;
        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new UpdateException($"Cuetra could not find its releases on GitHub ({UpdateSource.Repository}). Updates show here once the releases are public.");
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                throw new UpdateException("GitHub is limiting update checks right now. Try again in an hour.");
            if (!response.IsSuccessStatusCode)
                throw new UpdateException($"GitHub answered the update check with {(int)response.StatusCode} {response.ReasonPhrase}. Try again later.");
            body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new UpdateException($"Cuetra could not reach GitHub to check for updates ({ex.Message}). Check your internet connection and try again.", ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new UpdateException("GitHub did not answer the update check in time. Try again later.", ex);
        }

        JsonElement releases;
        try { releases = JsonDocument.Parse(body).RootElement; }
        catch (JsonException ex) { throw new UpdateException("GitHub sent an update list Cuetra could not read. Try again later.", ex); }
        if (releases.ValueKind != JsonValueKind.Array) throw new UpdateException("GitHub sent an update list Cuetra could not read. Try again later.");

        (ReleaseVersion Version, JsonElement Release)? newest = null;
        foreach (var release in releases.EnumerateArray())
        {
            if (Bool(release, "draft")) continue;
            if (!ReleaseVersion.TryParse(Str(release, "tag_name"), out var v)) continue;
            var markedPre = Bool(release, "prerelease");
            if (v.Channel == ReleaseChannel.Release ? markedPre : !markedPre) continue;
            if (!v.VisibleTo(wanted)) continue;
            if (newest is null || v > newest.Value.Version) newest = (v, release);
        }
        if (newest is null)
            return new UpdateCheckResult(current, null, false, "", null, null, $"No Cuetra {channel} update is on GitHub yet.");

        var (version, best) = newest.Value;
        var notes = Str(best, "body") is { Length: > 0 } b ? (b.Length > 100_000 ? b[..100_000] : b) : "No notes for this release.";
        notes = ReleaseNotes.ForGitHub(notes);
        DateTimeOffset? published = DateTimeOffset.TryParse(Str(best, "published_at"), out var p) ? p : null;
        if (!(version > installed))
            return new UpdateCheckResult(current, version.ToString(), false, notes, published, null, $"Cuetra is up to date (v{current}, {channel}).");

        var asset = FindAsset(best);
        var message = asset is null
            ? $"Cuetra v{version} is out, but its release has no update file Cuetra can check, so it cannot install it here. Get it from the Releases page."
            : $"Cuetra v{version} is ready to install.";
        return new UpdateCheckResult(current, version.ToString(), true, notes, published, asset, message);
    }

    ReleaseAsset? FindAsset(JsonElement release)
    {
        if (!release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (!string.Equals(Str(a, "name"), source.AssetName, StringComparison.Ordinal)) continue;
            var url = Str(a, "browser_download_url") ?? "";
            var digest = Str(a, "digest") ?? "";
            var size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
            var hash = Regex.Match(digest, "^sha256:([0-9a-fA-F]{64})$");
            if (!url.StartsWith(source.DownloadPrefix, StringComparison.Ordinal) || !hash.Success || size <= 0 || size > MaxDownload) return null;
            return new ReleaseAsset(url, size, hash.Groups[1].Value.ToLowerInvariant());
        }
        return null;
    }

    /// <summary>
    /// Downloads the update file to path. Throws UpdateException when it is not the size or the
    /// SHA-256 the release lists; the half-downloaded file is removed.
    /// </summary>
    public async Task DownloadAsync(ReleaseAsset asset, string path, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.Url);
            request.Headers.TryAddWithoutValidation("User-Agent", "Cuetra");
            request.Headers.TryAddWithoutValidation("Accept", "application/octet-stream");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new UpdateException($"GitHub answered the download with {(int)response.StatusCode} {response.ReasonPhrase}. Try again later.");
            // Redirects (GitHub sends the file from its storage) must stay on the same kind of address.
            var final = response.RequestMessage?.RequestUri;
            if (final is not null && final.Scheme != new Uri(asset.Url).Scheme)
                throw new UpdateException("The update download was sent to an address Cuetra does not trust, so it stopped.");

            using var sha = SHA256.Create();
            long total = 0;
            await using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[1 << 16];
                int read, last = -1;
                while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > asset.Size) throw new UpdateException("The update file is bigger than its release says. Cuetra did not use it. Try again later.");
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    var percent = (int)(total * 100 / asset.Size);
                    if (percent != last) { progress?.Report(percent); last = percent; }
                }
            }
            sha.TransformFinalBlock([], 0, 0);
            if (total != asset.Size) throw new UpdateException("The update download stopped before the end. Try again.");
            var got = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
            if (got != asset.Sha256) throw new UpdateException("The update file does not match the check GitHub lists for it, so Cuetra did not use it. Try again later.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            try { File.Delete(path); } catch (IOException) { }
            if (ex is UpdateException) throw;
            if (ex is HttpRequestException or IOException or TaskCanceledException)
                throw new UpdateException($"The update did not download ({ex.Message}). Check your internet connection and try again.", ex);
            throw;
        }
        catch (OperationCanceledException)
        {
            try { File.Delete(path); } catch (IOException) { }
            throw;
        }
    }

    static bool Bool(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    static string? Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
