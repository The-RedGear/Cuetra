using System.IO.Compression;
using System.Net;
using Cuetra.Core.Activity;
using Cuetra.Core.Storage;

namespace Cuetra.Core.Overlays;

/// <summary>One overlay found in what was dropped: the page, what it listens to, and what to know about it.</summary>
public sealed record FoundOverlay(string Name, string Page, OverlayPageKind Kind, IReadOnlyList<OverlayNote> Notes)
{
    /// <summary>A widget's other parts, relative to the root like Page. Null when the page names its own files.</summary>
    public string? Css { get; init; }
    public string? Js { get; init; }
    public string? Fields { get; init; }
    /// <summary>A piece of a page (as widget editors hold it) that Cuetra puts a page around.</summary>
    public bool IsFragment { get; init; }
    public string? WebAddress { get; init; }
    /// <summary>Streamer.bot actions its code runs, by id or name.</summary>
    public IReadOnlyList<(string? Id, string? Name)> Actions { get; init; } = Array.Empty<(string?, string?)>();
    /// <summary>What else it asks for that needs your permission, by request name (OverlayAsk.Can says what each means).</summary>
    public IReadOnlyList<string> Requests { get; init; } = Array.Empty<string>();
    /// <summary>What it reads from its own address, shown as settings.</summary>
    public IReadOnlyList<OverlayField> Options { get; init; } = Array.Empty<OverlayField>();
    /// <summary>The message it waits for from Streamer.bot actions, when Cuetra can make recipes that send it.</summary>
    public OverlayAlertMessage? Alerts { get; init; }
    public OverlayFit Fit => Notes.Any(n => n.Fit == OverlayFit.NeedsYou) ? OverlayFit.NeedsYou : Notes.Any(n => n.Fit == OverlayFit.Partly) ? OverlayFit.Partly : OverlayFit.Works;
}

/// <summary>What Cuetra found in a file, folder, zip, address or pasted code. Dispose removes anything unpacked to look at it.</summary>
public sealed class FoundOverlays(string root, IReadOnlyList<FoundOverlay> items, bool canLink, bool singleFile = false, string? staging = null) : IDisposable
{
    public string Root { get; } = root;
    public IReadOnlyList<FoundOverlay> Items { get; } = items;
    /// <summary>True when there is a folder of yours to keep using. A zip or pasted code can only be copied in.</summary>
    public bool CanLink { get; } = canLink;
    public bool SingleFile { get; } = singleFile;
    public string FolderName => Path.GetFileName(Root.TrimEnd('\\', '/'));

    public void Dispose()
    {
        if (staging is null) return;
        try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // Windows clears its temp folder later
    }
}

/// <summary>
/// Add your own on Overlays > Workspace: looks at a file, a folder, a zip, an address or pasted code,
/// works out what each page listens to, and puts it on the list. Your own files are only read, never changed.
/// Problems come back as ArgumentException with words for the streamer.
/// </summary>
public sealed class OverlayAdder(OverlayLibrary library, UserDataPaths paths, SecretStore secrets, ActivityLog activity)
{
    public const long MostBytes = 500L * 1024 * 1024;
    public const int MostFiles = 5000;
    const int MostText = 2 * 1024 * 1024;

    // ------------------------------------------------------------------ looking

    public FoundOverlays Look(string path)
    {
        path = path.Trim().Trim('"');
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(path, UriKind.Absolute, out var uri)) path = uri.LocalPath;
        if (path.Length == 0) throw new ArgumentException("Drop a file, a folder or a zip first.");
        var full = Path.GetFullPath(path);
        if (Directory.Exists(full)) { CheckRoot(full); return LookIn(full, null, canLink: true, null); }
        if (!File.Exists(full)) throw new ArgumentException($"There is nothing at {full}. Check that it is still there.");
        switch (Path.GetExtension(full).ToLowerInvariant())
        {
            case ".html" or ".htm":
                var root = RootFor(full);
                CheckRoot(root);
                return LookIn(root, full, canLink: true, null);
            case ".zip": return LookInZip(full);
            case ".rar" or ".7z": throw new ArgumentException("Cuetra opens .zip files. Unpack this one first, then drop the folder.");
            case ".js" or ".css" or ".json": throw new ArgumentException($"{Path.GetFileName(full)} is one part of an overlay. Drop the folder it is in, so Cuetra gets the page too.");
            case ".txt" when StemPart(full) is not null: throw new ArgumentException($"{Path.GetFileName(full)} is one part of a widget. Drop the folder it is in, so Cuetra gets the other parts too.");
            default: throw new ArgumentException($"{Path.GetFileName(full)} is not a web page. Drop an .html file, a folder or a .zip.");
        }
    }

    /// <summary>Code pasted from a widget editor: any of the four boxes can be empty, but not all.</summary>
    public FoundOverlays LookAtCode(string? html, string? css, string? js, string? fields)
    {
        if (string.IsNullOrWhiteSpace(html) && string.IsNullOrWhiteSpace(js)) throw new ArgumentException("Paste at least the HTML or the JS.");
        if (!string.IsNullOrWhiteSpace(fields))
            try { OverlayFields.Read(fields); } catch (ArgumentException ex) { throw new ArgumentException("Not added: " + ex.Message, ex); }
        var dir = Staging();
        try
        {
            File.WriteAllText(Path.Combine(dir, "widget.html"), html ?? "");
            if (!string.IsNullOrWhiteSpace(css)) File.WriteAllText(Path.Combine(dir, "widget.css"), css);
            if (!string.IsNullOrWhiteSpace(js)) File.WriteAllText(Path.Combine(dir, "widget.js"), js);
            if (!string.IsNullOrWhiteSpace(fields)) File.WriteAllText(Path.Combine(dir, "fields.json"), fields);
            return LookIn(dir, null, canLink: false, dir);
        }
        catch { Directory.Delete(dir, true); throw; }
    }

    /// <summary>
    /// A browser source address. A page on the web is read once to see what it listens to. Addresses that
    /// hold a private key (StreamElements, Streamlabs) are turned down and not kept: they already work in OBS.
    /// </summary>
    public async Task<FoundOverlays> LookAtAddressAsync(string address, HttpClient http, CancellationToken ct = default)
    {
        address = address.Trim();
        if (address.StartsWith("file:", StringComparison.OrdinalIgnoreCase) || address.Length > 2 && address[1] == ':' || address.StartsWith(@"\\")) return Look(address);
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) throw new ArgumentException("That is not an address. Copy the whole URL from the browser source, starting with https://.");
        var host = uri.Host.ToLowerInvariant();
        bool On(string site) => host == site || host.EndsWith("." + site, StringComparison.Ordinal);
        if (uri.IsLoopback || host.EndsWith(".localhost", StringComparison.Ordinal)) throw new ArgumentException("That address is on this PC. If it is one of Cuetra's, it already works. Otherwise drop the page's own folder here instead.");
        if (On("streamelements.com") || On("streamlabs.com") || On("tipeeestream.com") || On("own3d.pro"))
            throw new ArgumentException($"That address has your private {(On("streamelements.com") ? "StreamElements" : On("streamlabs.com") ? "Streamlabs" : "overlay")} key in it, and it already works in OBS as it is, so Cuetra did not keep it. To run the widget from Cuetra, open its editor on their site and use Paste code here.");
        if (uri.Scheme == "http") throw new ArgumentException("Cuetra only loads pages from https addresses. If the page is yours, drop its folder here instead.");
        var (text, from) = await FetchAsync(http, uri, ct).ConfigureAwait(false);
        var code = text;
        foreach (var script in OverlayWeb.Scripts(text, from).Take(12))
            try { code += "\n" + await http.GetStringAsync(script, ct).ConfigureAwait(false); } catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { }
        var kind = OverlayPageKinds.Of(code);
        var notes = OverlayPageKinds.Notes(kind, code);
        notes.Add(new(OverlayFit.Partly, $"It lives on {uri.Host}, so it needs that site to be up, and it is not in your backups."));
        var name = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Match(text, "<title>([^<]{1,60})</title>", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Groups[1].Value).Trim();
        return new(uri.Host, new[] { new FoundOverlay(name.Length > 0 ? name : uri.Host, "index.html", kind, notes) { WebAddress = address } }, canLink: false);
    }

    internal static async Task<(string Html, Uri From)> FetchAsync(HttpClient http, Uri uri, CancellationToken ct)
    {
        try
        {
            using var res = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) throw new ArgumentException($"{uri.Host} answered {(int)res.StatusCode} {res.ReasonPhrase}. Open the address in your browser to check it.");
            if (res.Content.Headers.ContentType?.MediaType is { } type && !type.Contains("html", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"That address is a file ({type}), not a page.");
            if (res.Content.Headers.ContentLength > MostText) throw new ArgumentException("That page is too big to be an overlay.");
            return (await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false), res.RequestMessage?.RequestUri ?? uri);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested) { throw new ArgumentException($"Cuetra could not reach {uri.Host}. Check the address and your internet connection.", ex); }
    }

    FoundOverlays LookInZip(string zipPath)
    {
        var dir = Staging();
        try
        {
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                var root = dir + Path.DirectorySeparatorChar;
                long bytes = 0; var files = 0;
                foreach (var e in zip.Entries)
                {
                    if (e.Name.Length == 0 || e.FullName.Contains("__MACOSX") || !OverlayFiles.IsWeb(e.Name)) continue;
                    if (++files > MostFiles) throw new ArgumentException($"That zip has more than {MostFiles} files. Zip only the overlay.");
                    var to = Path.GetFullPath(Path.Combine(dir, e.FullName));
                    if (!to.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("That zip has files that would land outside its own folder, so Cuetra did not open it.");
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    // The size in a zip's list can lie, so what comes out is counted.
                    using var source = e.Open();
                    using var target = File.Create(to);
                    var buffer = new byte[81920];
                    for (int n; (n = source.Read(buffer)) > 0;)
                    {
                        if ((bytes += n) > MostBytes) throw new ArgumentException("That zip unpacks to more than 500 MB, which is too big for an overlay.");
                        target.Write(buffer, 0, n);
                    }
                }
            }
            // Most zips hold one folder: that folder is the overlay, and gives it its name.
            var inside = dir;
            while (Directory.GetFiles(inside).Length == 0 && Directory.GetDirectories(inside) is { Length: 1 } only) inside = only[0];
            var found = LookIn(inside, null, canLink: false, dir);
            if (inside != dir || found.Items.Count != 1) return found;
            return new(inside, new[] { found.Items[0] with { Name = Path.GetFileNameWithoutExtension(zipPath) } }, canLink: false, staging: dir);
        }
        catch (InvalidDataException ex) { TryDelete(dir); throw new ArgumentException("That zip is damaged. Download it again.", ex); }
        catch { TryDelete(dir); throw; }
    }

    static void TryDelete(string dir) { try { Directory.Delete(dir, true); } catch (IOException) { } }

    static string Staging()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Cuetra", "overlay-" + Guid.NewGuid().ToString("n")[..10]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>A page that reaches up with ../ needs the folder above it too. At most three up.</summary>
    internal static string RootFor(string page)
    {
        var root = Path.GetDirectoryName(page)!;
        foreach (var (path, _, _) in OverlayPageKinds.Asks(page, Text(page), root).Where(a => a.Sure && File.Exists(a.Path)).ToList())
            for (var up = 0; up < 3 && !OverlayFiles.IsInside(root, path) && Path.GetDirectoryName(root) is { } above; up++) root = above;
        return root;
    }

    /// <summary>A folder this wide would let a page read things that are not part of it.</summary>
    void CheckRoot(string root)
    {
        root = Path.GetFullPath(root).TrimEnd('\\', '/');
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var show = Path.GetFullPath(paths.Root);
        if (Path.GetPathRoot(root)?.TrimEnd('\\', '/') == root || home.Length > 0 && OverlayFiles.IsInside(root, home) || home.Equals(root, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"{root} holds much more than an overlay. Pick the overlay's own folder.");
        if (OverlayFiles.IsInside(root, show) || root.Equals(show, StringComparison.OrdinalIgnoreCase) || OverlayFiles.IsInside(show, root) && !OverlayFiles.IsInside(library.Folder, root) && !library.Folder.Equals(root, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("That folder has Cuetra's own files in it. Pick the overlay's own folder.");
    }

    FoundOverlays LookIn(string root, string? only, bool canLink, string? staging)
    {
        var items = new List<FoundOverlay>();
        var folders = only is not null ? new List<string> { Path.GetDirectoryName(only)! } : OverlayFiles.Folders(root);
        string Rel(string f) => Path.GetRelativePath(root, f).Replace('\\', '/');
        foreach (var dir in folders)
        {
            var files = Directory.GetFiles(dir).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            var pages = only is not null ? new List<string> { only } : files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".html" or ".htm" || StemPart(f) == "html").ToList();
            foreach (var page in pages)
            {
                if (items.Count >= OverlayLibrary.MostFromFolder) break;
                items.Add(LookAt(root, page, files, pages.Count, Rel));
            }
        }
        if (items.Count == 0)
        {
            if (folders.SelectMany(Directory.GetFiles).Any(f => StemPart(f) is "js" || Path.GetExtension(f).Equals(".js", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("There is JavaScript here but no page to show it on. If it came from a widget editor, use Paste code and paste each box.");
            throw new ArgumentException($"There are no web pages in {Path.GetFileName(root.TrimEnd('\\', '/'))}. An overlay has at least one .html file.");
        }
        if (File.Exists(Path.Combine(root, "package.json")) && items.All(i => i.Notes.Any(n => n.Fit == OverlayFit.NeedsYou)))
            items = items.Select(i => i with { Notes = i.Notes.Prepend(new(OverlayFit.NeedsYou, "This looks like the source of a project that has to be built first. Build it, then add the folder it makes, often called dist or build.")).ToList() }).ToList();
        return new(root, items, canLink, only is not null, staging);
    }

    FoundOverlay LookAt(string root, string page, List<string> beside, int pagesHere, Func<string, string> rel)
    {
        var html = Text(page);
        var asks = OverlayPageKinds.Asks(page, html, root).ToList();
        var code = html;
        foreach (var a in asks.Where(a => a.Sure && Path.GetExtension(a.Path).ToLowerInvariant() is ".js" or ".mjs" && File.Exists(a.Path)).Take(30)) code += "\n" + Text(a.Path);

        // A widget's parts sit next to each other without naming each other, because the widget editor joins them.
        var stem = Path.GetFileNameWithoutExtension(page);
        string? Part(string part, params string[] ext)
        {
            var c = beside.Where(f => (ext.Contains(Path.GetExtension(f).ToLowerInvariant()) || StemPart(f) == part) && !asks.Any(a => a.Path.Equals(f, StringComparison.OrdinalIgnoreCase)) && !f.Equals(page, StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(f).ToLowerInvariant() is not ("package.json" or "package-lock.json" or "tsconfig.json" or "manifest.json")).ToList();
            var same = c.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase)) ?? c.FirstOrDefault(f => StemPart(f) == part);
            return same ?? (pagesHere == 1 ? c.FirstOrDefault() : null);
        }
        var fragment = !html.Contains("<html", StringComparison.OrdinalIgnoreCase) && !html.Contains("<!doctype", StringComparison.OrdinalIgnoreCase);
        var js = Part("js", ".js"); var css = Part("css", ".css"); var fields = Part("fields", ".json");
        var fieldsText = fields is null ? "" : Text(fields);
        if (fields is not null && !(fieldsText.Contains("\"type\"") && fieldsText.Contains("\"label\""))) fields = null;
        var kind = OverlayPageKinds.Of(code + "\n" + (js is null ? "" : Text(js)));
        if (kind == OverlayPageKind.Plain && fields is not null && fragment) kind = OverlayPageKind.StreamElements;
        var widget = kind.IsWidget() || fragment && js is not null;
        if (!widget) { js = css = fields = null; }
        else { if (js is not null) code += "\n" + Text(js); }

        var notes = OverlayPageKinds.Notes(kind, code);
        if (fields is not null)
            try { OverlayFields.Read(fieldsText); }
            catch (ArgumentException ex) { notes.Insert(0, new(OverlayFit.NeedsYou, $"It runs without settings, because {ex.Message}")); }
        var missing = asks.Where(a => a.Sure && !File.Exists(a.Path)).Select(a => a.As).ToList();
        if (missing.Count > 0) notes.Insert(0, new(OverlayFit.NeedsYou, $"It asks for {string.Join(", ", missing.Take(3))}{(missing.Count > 3 ? $" and {missing.Count - 3} more" : "")}, which {(missing.Count == 1 ? "is" : "are")} not there. Add the folder that has {(missing.Count == 1 ? "it" : "them")}."));
        if (code.Contains("streamerbot-client", StringComparison.OrdinalIgnoreCase) && missing.Count == 0 && kind == OverlayPageKind.StreamerBot && code.Contains("wss://", StringComparison.OrdinalIgnoreCase) && !code.Contains("ws://", StringComparison.OrdinalIgnoreCase))
            notes.Add(new(OverlayFit.Partly, "It connects with wss://, which goes to a server on the internet instead of Cuetra."));
        var name = stem.ToLowerInvariant() is "index" or "widget" or "html" or "main" or "overlay" ? Path.GetFileName(Path.GetDirectoryName(page)!) : stem;
        if (name.StartsWith("overlay-", StringComparison.Ordinal) && page.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) name = kind.Title();
        var options = kind.IsWidget() || fragment ? Array.Empty<OverlayField>() : OverlayOptions.Of(page, root);
        if (OverlayOptions.PlatformSwitches(options) is { Count: > 0 } off)
            notes.Add(new(OverlayFit.Works, $"By itself it shows nothing until {off[0].Key} or another platform is turned on in its address. Cuetra turns on the platforms you have connected. All of its options are settings here, and the address in OBS stays the same."));
        else if (options.Count > 0) notes.Add(new(OverlayFit.Works, "The options it reads from its address are settings here, and the address in OBS stays the same."));
        var alerts = kind == OverlayPageKind.StreamerBot ? OverlayAlertMessage.In(code) : null;
        var wants = kind == OverlayPageKind.StreamerBot ? OverlayPageKinds.Wants(code) : (Array.Empty<(string?, string?)>(), Array.Empty<string>());
        return new(name, rel(page), kind, notes) { Options = options, Alerts = alerts, Actions = wants.Actions, Requests = wants.Requests, Css = css is null ? null : rel(css), Js = js is null ? null : rel(js), Fields = fields is null ? null : rel(fields), IsFragment = widget && fragment };
    }

    /// <summary>html, css, js or fields for the files widget sellers pack as HTML.txt, CSS.txt, JS.txt and FIELDS.txt. Null for anything else.</summary>
    static string? StemPart(string file)
    {
        if (!Path.GetExtension(file).Equals(".txt", StringComparison.OrdinalIgnoreCase)) return null;
        return Path.GetFileNameWithoutExtension(file).ToLowerInvariant() switch { "html" => "html", "css" => "css", "js" or "javascript" => "js", "fields" or "field" or "json" => "fields", _ => null };
    }

    static string Text(string file)
    {
        try { return new FileInfo(file).Length > MostText ? "" : File.ReadAllText(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    // ------------------------------------------------------------------ adding

    /// <summary>
    /// Puts what was found on the list. Copy: the files go into UserData/Overlays, so backups have them.
    /// Otherwise Cuetra reads them where they are, and OBS follows every save.
    /// </summary>
    /// <param name="allow">Lets Streamer.bot pages do what their code says: run the recipes findRecipe gives for their actions, and make their other requests.</param>
    /// <param name="platforms">The chats you have connected. A page that starts with every platform off gets these turned on, or Twitch when there are none.</param>
    public IReadOnlyList<OverlayEntry> Add(FoundOverlays found, bool copy, string? name = null, bool allow = false, Func<string?, string?, string?>? findRecipe = null, IReadOnlyCollection<string>? platforms = null)
    {
        if (library.Broken) throw new ArgumentException($"Overlays/{OverlayLibrary.FileName} could not be read, so nothing can be added. Fix or delete that file first.");
        if (!found.CanLink) copy = true;
        var group = found.Items.Count > 1 ? found.FolderName : null;
        string? root = found.Items[0].WebAddress is not null ? null : copy ? CopyIn(found, name) : library.StoredPath(found.Root);
        var entries = new List<OverlayEntry>();
        foreach (var f in found.Items)
        {
            var c = new OverlayConnection { Kind = f.Kind, Root = root ?? "", Copied = copy && root is not null, SingleFile = found.SingleFile && !copy, Css = f.Css, Js = f.Js, Fields = f.Fields, IsFragment = f.IsFragment };
            var e = new OverlayEntry { Name = found.Items.Count == 1 && !string.IsNullOrWhiteSpace(name) ? name.Trim() : f.Name, Group = group, Path = root is null ? f.Page : library.StoredPath(Path.Combine(library.RootOf(c), f.Page)), Connected = c };
            foreach (var (platform, key) in OverlayOptions.PlatformSwitches(f.Options))
                if (platforms is { Count: > 0 } ? platforms.Contains(platform, StringComparer.OrdinalIgnoreCase) : platform == "twitch") c.Values[key] = true;
            if (allow)
            {
                c.Allows.AddRange(f.Requests);
                foreach (var (id, action) in f.Actions)
                    if (findRecipe?.Invoke(id, action) is { } recipe) c.Runs[id is { Length: > 0 } ? id : action!] = recipe;
            }
            if (f.WebAddress is { } web)
            {
                // An address can carry a key of its own. Those stay with the sign-ins, out of the list and its backups.
                if (OverlayWeb.HasKey(web)) { secrets.Save(OverlayWeb.SecretName(e.Id), web); c.WebAddress = new Uri(web).Host; c.WebIsSecret = true; }
                else c.WebAddress = web;
                e.Path = "web:" + e.Id;
            }
            entries.Add(e);
        }
        var added = library.AddConnected(entries);
        foreach (var e in added)
            activity.Info("overlays", $"Added {e.Name} ({e.Connected!.Kind.Title()}). " + (e.Connected.WebAddress is not null ? "Cuetra loads it from its site." : copy ? "Cuetra has its own copy, and backups include it." : $"Cuetra uses your files in {found.Root}. They are not in backups."));
        return added;
    }

    /// <summary>Copies the overlay's files into Overlays/_added. A single page brings only the files it names.</summary>
    string CopyIn(FoundOverlays found, string? name)
    {
        var wanted = found.SingleFile ? OverlayFiles.Used(Path.Combine(found.Root, found.Items[0].Page), found.Root, new[] { found.Items[0].Css, found.Items[0].Js, found.Items[0].Fields }) : OverlayFiles.InFolder(found.Root).ToList();
        if (wanted.Count > MostFiles) throw new ArgumentException($"That folder has more than {MostFiles} files. Pick only the overlay's folder.");
        if (wanted.Sum(f => new FileInfo(f).Length) > MostBytes) throw new ArgumentException("That is more than 500 MB, which would make every backup huge. Keep using your folder instead.");
        var stem = OverlayFiles.SafeName(!string.IsNullOrWhiteSpace(name) ? name : found.Items.Count == 1 ? found.Items[0].Name : found.FolderName);
        var parent = Path.Combine(library.Folder, OverlayFiles.AddedFolder);
        var to = Path.Combine(parent, stem);
        for (var n = 2; Directory.Exists(to); n++) to = Path.Combine(parent, $"{stem}-{n}");
        try
        {
            foreach (var f in wanted)
            {
                var target = Path.Combine(to, Path.GetRelativePath(found.Root, f));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(f, target);
                File.SetAttributes(target, FileAttributes.Normal);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(to);
            throw new ArgumentException($"The files could not be copied: {ex.Message}", ex);
        }
        return library.StoredPath(to);
    }
}

/// <summary>Pages that live on a website.</summary>
static class OverlayWeb
{
    public static string SecretName(string id) => "overlay-" + id + "-address";

    public static bool HasKey(string address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var u) && (u.UserInfo.Length > 0 || System.Text.RegularExpressions.Regex.IsMatch(u.Query + u.Fragment, @"(token|key|secret|passw|auth|jwt)[^&=]*=[^&]", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

    /// <summary>The scripts a page loads from its own site, so what it listens to can be read there.</summary>
    public static IEnumerable<Uri> Scripts(string html, Uri from) =>
        System.Text.RegularExpressions.Regex.Matches(html, "<script[^>]+src\\s*=\\s*[\"']([^\"']+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Select(m => Uri.TryCreate(from, WebUtility.HtmlDecode(m.Groups[1].Value), out var u) ? u : null).OfType<Uri>().Where(u => u.Host == from.Host && u.Scheme == "https");
}

/// <summary>Which files belong to an overlay, and what each one is.</summary>
public static class OverlayFiles
{
    /// <summary>Where copies go, under UserData/Overlays. Never served at /o/, so an added page only ever runs on its own address.</summary>
    public const string AddedFolder = "_added";
    /// <summary>Pictures and sounds picked in an overlay's settings, one folder per overlay.</summary>
    public const string PickedFolder = "_picked";

    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8", [".htm"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".mjs"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8", [".map"] = "application/json; charset=utf-8", [".txt"] = "text/plain; charset=utf-8", [".csv"] = "text/csv; charset=utf-8", [".xml"] = "text/xml; charset=utf-8", [".wasm"] = "application/wasm",
        [".svg"] = "image/svg+xml", [".png"] = "image/png", [".apng"] = "image/apng", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp", [".avif"] = "image/avif", [".ico"] = "image/x-icon", [".bmp"] = "image/bmp",
        [".mp3"] = "audio/mpeg", [".wav"] = "audio/wav", [".ogg"] = "audio/ogg", [".oga"] = "audio/ogg", [".opus"] = "audio/ogg", [".m4a"] = "audio/mp4", [".aac"] = "audio/aac", [".flac"] = "audio/flac",
        [".webm"] = "video/webm", [".mp4"] = "video/mp4", [".mov"] = "video/quicktime", [".woff2"] = "font/woff2", [".woff"] = "font/woff", [".ttf"] = "font/ttf", [".otf"] = "font/otf",
        [".glb"] = "model/gltf-binary", [".gltf"] = "model/gltf+json", [".lottie"] = "application/zip",
    };

    /// <summary>A kind of file web pages use. Anything else in the folder is never copied or served.</summary>
    public static bool IsWeb(string name) => Types.ContainsKey(Path.GetExtension(name)) && !Path.GetFileName(name).StartsWith('.');
    public static string TypeOf(string name) => Types.GetValueOrDefault(Path.GetExtension(name), "application/octet-stream");
    public static bool IsData(string name) => Path.GetExtension(name).ToLowerInvariant() is ".json" or ".txt" or ".csv" or ".xml";

    public static bool IsInside(string folder, string path) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    static bool Skip(string dir) => Path.GetFileName(dir) is var n && (n.StartsWith('.') || n.StartsWith("__") || n.Equals("node_modules", StringComparison.OrdinalIgnoreCase)) || new DirectoryInfo(dir).LinkTarget is not null;

    /// <summary>The folder and those under it, at most five deep.</summary>
    public static List<string> Folders(string root)
    {
        var all = new List<string>();
        void Walk(string dir, int depth)
        {
            all.Add(dir);
            if (depth >= 5 || all.Count > 2000) return;
            try { foreach (var d in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase)) if (!Skip(d)) Walk(d, depth + 1); }
            catch (UnauthorizedAccessException) { }
        }
        Walk(root, 0);
        return all;
    }

    public static IEnumerable<string> InFolder(string root) => Folders(root).SelectMany(Directory.GetFiles).Where(IsWeb);

    /// <summary>A page and every file it names, and those they name, staying inside the root.</summary>
    public static List<string> Used(string page, string root, IEnumerable<string?>? also = null)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new Queue<string>(new[] { page }.Concat((also ?? Array.Empty<string?>()).OfType<string>().Select(a => Path.GetFullPath(Path.Combine(root, a)))));
        // Each name is looked up once: on a network drive every look takes a moment, and scripts name the same files over and over.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (next.TryDequeue(out var f) && found.Count < OverlayAdder.MostFiles)
        {
            if (!seen.Add(f) || !IsInside(root, f) || !File.Exists(f) || !IsWeb(f) || !found.Add(Path.GetFullPath(f))) continue;
            if (Path.GetExtension(f).ToLowerInvariant() is not (".html" or ".htm" or ".js" or ".mjs" or ".css") || new FileInfo(f).Length > 2 * 1024 * 1024) continue;
            var text = File.ReadAllText(f);
            foreach (var a in OverlayPageKinds.Asks(f, text, root)) next.Enqueue(a.Path);
            foreach (var dir in OverlayPageKinds.Folders(page, text, seen)) foreach (var x in Directory.GetFiles(dir)) next.Enqueue(x);
            // A script's file names are relative to the page, not to the script.
            if (!f.Equals(page, StringComparison.OrdinalIgnoreCase)) foreach (var a in OverlayPageKinds.Asks(page, text, root)) next.Enqueue(a.Path);
        }
        return found.ToList();
    }

    public static string SafeName(string name)
    {
        var s = new string(name.Trim().ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        while (s.Contains("--")) s = s.Replace("--", "-");
        return s.Length == 0 ? "overlay" : s.Length > 60 ? s[..60] : s;
    }
}
