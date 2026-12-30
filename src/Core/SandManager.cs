using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SandVisor;

public enum CompatibilityResult { PassedLiveBoot, Unconfirmed, NotTested }
public enum IsoVerification { Verified, Unverified, Failed }
public enum IsoDownloadStatus { Queued, Downloading, Paused, Complete, Failed, Canceled }

public sealed record CompatibilityRecord(
    string Id, string Distribution, string Version, string Desktop, string Architecture,
    CompatibilityResult Result, DateOnly? TestDate, int Cpu, int MemoryMiB, int VideoMiB,
    Graphics Graphics, Accelerator Accelerator, int DiskGiB, string BootResult,
    string[] KnownIssues, string[] Evidence, string OfficialWebsite);

public sealed record IsoOffer(
    string Id, string Distribution, string Version, string Desktop, string Architecture,
    string Url, string ChecksumUrl, string Sha256, long? SizeBytes, string FileName,
    string OfficialWebsite, bool CompatibilityConfirmed, int Cpu, int MemoryMiB,
    int VideoMiB, Graphics Graphics, int DiskGiB);

public sealed record IsoProgress(
    string Id, string OfferId, string Distribution, string FileName, string Path,
    IsoDownloadStatus Status, IsoVerification Verification, long DownloadedBytes,
    long? TotalBytes, double BytesPerSecond, DateTimeOffset Updated,
    string? Error = null)
{
    public double? Percent => TotalBytes is > 0 ? Math.Clamp(DownloadedBytes * 100.0 / TotalBytes.Value, 0, 100) : null;
    public TimeSpan? Remaining => TotalBytes is > 0 && BytesPerSecond > 0
        ? TimeSpan.FromSeconds(Math.Max(0, (TotalBytes.Value - DownloadedBytes) / BytesPerSecond)) : null;
}

/// <summary>
/// Local compatibility records plus a small set of official release-index providers.
/// Release data is cached; ISO bytes are only fetched after an explicit Download action.
/// </summary>
public sealed class SandManagerService
{
    private const string DebianIndex = "https://cloudfront.debian.net/debian-cd/current-live/amd64/iso-hybrid/";
    private const string UbuntuIndex = "https://releases.ubuntu.com/";
    private const string FedoraPage = "https://fedoraproject.org/workstation/download/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(45) };
    private readonly string root;
    private readonly string compatibilityPath;
    private readonly string cachePath;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, CancellationTokenSource> running = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> stopReason = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> speedEpoch = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> speedBytes = new(StringComparer.Ordinal);
    private readonly object sync = new();
    private List<CompatibilityRecord> compatibility = [];
    private List<IsoOffer> offers = [];
    private List<IsoProgress> downloads = [];
    public string StorageDirectory { get; private set; }
    public event EventHandler? Changed;

    public SandManagerService(string root)
    {
        this.root = Path.GetFullPath(root);
        compatibilityPath = Path.Combine(this.root, "sandmanager-compatibility.json");
        cachePath = Path.Combine(this.root, "sandmanager-catalog-cache.json");
        StorageDirectory = Path.Combine(this.root, "media", "isos");
        Directory.CreateDirectory(StorageDirectory);
        LoadCompatibility();
        LoadState();
        BuildKnownOffers();
        _ = LoadCachedOffers();
    }

    public IReadOnlyList<CompatibilityRecord> Compatibility { get { lock(sync) return compatibility.ToArray(); } }
    public IReadOnlyList<IsoOffer> Offers { get { lock(sync) return offers.ToArray(); } }
    public IReadOnlyList<IsoProgress> Downloads { get { lock(sync) return downloads.ToArray(); } }

    private void LoadCompatibility()
    {
        if (File.Exists(compatibilityPath))
        {
            try { compatibility = JsonSerializer.Deserialize<List<CompatibilityRecord>>(File.ReadAllText(compatibilityPath), Library.Json) ?? []; }
            catch (Exception ex) when (ex is IOException or JsonException) { compatibility = []; }
        }
        if (compatibility.Count != 0) return;
        var source = Path.Combine(root, "catalog", "compatibility.json");
        if (!File.Exists(source)) return;
        compatibility = JsonSerializer.Deserialize<List<CompatibilityRecord>>(File.ReadAllText(source), Library.Json) ?? [];
        SaveCompatibility();
    }

    private void SaveCompatibility()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(compatibilityPath)!);
        var tmp = compatibilityPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(compatibility, Library.Json));
        File.Move(tmp, compatibilityPath, true);
    }

    public void AddOrUpdateCompatibility(CompatibilityRecord record)
    {
        if (string.IsNullOrWhiteSpace(record.Id) || string.IsNullOrWhiteSpace(record.Distribution) || string.IsNullOrWhiteSpace(record.Version))
            throw new ArgumentException("A test record needs an ID, distribution and exact version.");
        lock (sync)
        {
            int index = compatibility.FindIndex(x => x.Id == record.Id);
            if (index < 0) compatibility.Add(record); else compatibility[index] = record;
            SaveCompatibility();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void LoadState()
    {
        string statePath = Path.Combine(root, "sandmanager-downloads.json");
        if (!File.Exists(statePath)) return;
        try
        {
            var saved = JsonSerializer.Deserialize<DownloadState>(File.ReadAllText(statePath), Library.Json);
            if (saved is null) return;
            if (Directory.Exists(saved.StorageDirectory)) StorageDirectory = saved.StorageDirectory;
            downloads = saved.Downloads.Select(x =>
            {
                var restored = x.Status is IsoDownloadStatus.Downloading or IsoDownloadStatus.Queued
                    ? x with { Status = IsoDownloadStatus.Paused, BytesPerSecond = 0 } : x;
                var partial = restored.Path + ".part";
                return restored.Status is IsoDownloadStatus.Paused or IsoDownloadStatus.Canceled && File.Exists(partial)
                    ? restored with { DownloadedBytes = new FileInfo(partial).Length } : restored;
            }).ToList();
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
    }
    private sealed record DownloadState(string StorageDirectory, List<IsoProgress> Downloads);

    private void SaveState()
    {
        var state = new DownloadState(StorageDirectory, downloads);
        string path = Path.Combine(root, "sandmanager-downloads.json");
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(state, Library.Json));
        File.Move(tmp, path, true);
    }

    private CompatibilityRecord? LatestTest(string distro, string desktop) => compatibility
        .Where(x => x.Distribution.Equals(distro, StringComparison.OrdinalIgnoreCase) && x.Desktop.Equals(desktop, StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(x => x.TestDate).FirstOrDefault();

    private bool IsExactConfirmed(IsoOffer offer) => compatibility.Any(x =>
        x.Result == CompatibilityResult.PassedLiveBoot &&
        x.Distribution.Equals(offer.Distribution, StringComparison.OrdinalIgnoreCase) &&
        x.Desktop.Equals(offer.Desktop, StringComparison.OrdinalIgnoreCase) &&
        VersionKey(x.Version) == VersionKey(offer.Version));
    private static string VersionKey(string version)
    {
        string key = Regex.Match(version, @"\d+(?:\.\d+)*").Value;
        var parts = key.Split('.').ToList();
        while (parts.Count > 1 && parts[^1] == "0") parts.RemoveAt(parts.Count - 1);
        return string.Join('.', parts);
    }

    private void BuildKnownOffers()
    {
        var list = new List<IsoOffer>();
        var debianDesktops = new[] { "XFCE", "GNOME", "KDE Plasma", "Cinnamon", "LXDE", "LXQt", "MATE" };
        foreach (var desktop in debianDesktops)
        {
            var test = LatestTest("Debian", desktop);
            list.Add(new("debian-live-" + Slug(desktop), "Debian", "13.8 Live", desktop, "x86_64", "", DebianIndex + "SHA256SUMS", "", null, "",
                "https://www.debian.org/", test?.Result == CompatibilityResult.PassedLiveBoot && VersionKey(test.Version) == VersionKey("13.8 Live"),
                test?.Cpu ?? 2, test?.MemoryMiB ?? (desktop is "GNOME" or "KDE Plasma" ? 2048 : 1024), test?.VideoMiB ?? 128,
                test?.Graphics ?? Graphics.Qxl, test?.DiskGiB ?? 24));
        }
        AddPopular(list, "Ubuntu", "Ubuntu Desktop LTS", "GNOME", "https://ubuntu.com/download/desktop", "ubuntu", 4096, 256, 30);
        AddPopular(list, "Fedora", "Fedora Workstation", "GNOME", "https://fedoraproject.org/workstation/", "fedora", 4096, 256, 40);
        foreach (var desktop in new[] { "KDE Plasma", "XFCE", "Cinnamon", "LXQt", "MATE" })
            AddPopular(list, "Fedora", "Fedora Spins", desktop, "https://fedoraproject.org/spins/", "fedora-" + Slug(desktop), 4096, 256, 40);
        AddPopular(list, "Linux Mint", "Linux Mint XFCE", "XFCE", "https://linuxmint.com/download.php", "mint-xfce", 3072, 128, 30);
        AddPopular(list, "Linux Mint", "Linux Mint Cinnamon", "Cinnamon", "https://linuxmint.com/download.php", "mint-cinnamon", 4096, 128, 30);
        AddPopular(list, "Linux Mint", "Linux Mint MATE", "MATE", "https://linuxmint.com/download.php", "mint-mate", 3072, 128, 30);
        foreach (var record in compatibility.Where(x => !x.Distribution.Equals("Debian", StringComparison.OrdinalIgnoreCase)))
            list.Add(new("testrecord-" + record.Id, record.Distribution, record.Version, record.Desktop, record.Architecture, "", "", "", null, "",
                record.OfficialWebsite, record.Result == CompatibilityResult.PassedLiveBoot, record.Cpu, record.MemoryMiB, record.VideoMiB,
                record.Graphics, record.DiskGiB));
        foreach (var desktop in new[] { "GNOME", "KDE Plasma" })
            AddPopular(list, "openSUSE Tumbleweed", "openSUSE Tumbleweed", desktop, "https://get.opensuse.org/tumbleweed/", "opensuse-" + Slug(desktop), 2048, 128, 24);
        foreach (var desktop in new[] { "KDE Plasma", "Fluxbox" })
            AddPopular(list, "MX Linux", "MX Linux", desktop, "https://mxlinux.org/download-links/", "mx-" + Slug(desktop), 2048, 128, 24);
        lock (sync) offers = list;
    }
    private void AddPopular(List<IsoOffer> list, string distro, string edition, string desktop, string official, string provider, int ram, int video, int disk)
    {
        list.Add(new(provider, distro, "Current stable (discovered on refresh)", desktop, "x86_64", "", "", "", null, "",
            official, false, 2, ram, video, Graphics.Qxl, disk));
    }
    private static string Slug(string value) => Regex.Replace(value.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');

    private async Task LoadCachedOffers()
    {
        if (!File.Exists(cachePath)) return;
        try
        {
            var cached = JsonSerializer.Deserialize<List<IsoOffer>>(await File.ReadAllTextAsync(cachePath), Library.Json);
            if (cached is null) return;
            lock (sync)
            {
                var map = cached.ToDictionary(x => x.Id, StringComparer.Ordinal);
                offers = offers.Select(x => map.TryGetValue(x.Id, out var saved) ? saved with { CompatibilityConfirmed = IsExactConfirmed(saved) } : x).ToList();
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex) when (ex is IOException or JsonException) { }
    }

    public async Task RefreshCatalogAsync(CancellationToken token = default)
    {
        var discovered = new Dictionary<string, IsoOffer>(StringComparer.Ordinal);
        var errors = new List<string>();
        foreach (var provider in new Func<CancellationToken, Task<IsoOffer[]>>[] { DiscoverDebianAsync, DiscoverUbuntuAsync, DiscoverFedoraAsync, DiscoverMintAsync })
        {
            try { foreach (var offer in await provider(token)) discovered[offer.Id] = offer; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or InvalidDataException)
            { errors.Add(ex.Message); }
        }
        lock (sync)
        {
            offers = offers.Select(x => discovered.TryGetValue(x.Id, out var found) ? found with { CompatibilityConfirmed = IsExactConfirmed(found) } : x).ToList();
            File.WriteAllText(cachePath, JsonSerializer.Serialize(offers, Library.Json));
        }
        Changed?.Invoke(this, EventArgs.Empty);
        if (discovered.Count == 0) throw new IOException("The official release indexes could not be reached. The cached catalog is still available. " + string.Join(" | ", errors));
    }

    private static async Task<string> GetText(string url, CancellationToken token)
    {
        using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseContentRead, token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token);
    }
    private static async Task<IsoOffer[]> DiscoverDebianAsync(CancellationToken token)
    {
        string sums = await GetText(DebianIndex + "SHA256SUMS", token);
        var found = new List<IsoOffer>();
        foreach (Match m in Regex.Matches(sums, @"(?m)^([a-fA-F0-9]{64})\s+debian-live-([0-9.]+)-amd64-(cinnamon|gnome|kde|lxde|lxqt|mate|xfce)\.iso$"))
        {
            string desktop = m.Groups[3].Value switch { "kde" => "KDE Plasma", var x => x.ToUpperInvariant() };
            var prior = new Dictionary<string, IsoOffer>(StringComparer.Ordinal);
            string id = "debian-live-" + Slug(desktop);
            string file = $"debian-live-{m.Groups[2].Value}-amd64-{m.Groups[3].Value}.iso";
            found.Add(new(id, "Debian", m.Groups[2].Value + " Live", desktop, "x86_64", DebianIndex + file, DebianIndex + "SHA256SUMS", m.Groups[1].Value.ToLowerInvariant(), null, file,
                "https://www.debian.org/", false, 2, desktop is "GNOME" or "KDE Plasma" ? 2048 : 1024, 128, Graphics.Qxl, 24));
        }
        if (found.Count == 0) throw new InvalidDataException("Debian SHA256SUMS contained no supported amd64 desktop images.");
        return found.ToArray();
    }
    private static async Task<IsoOffer[]> DiscoverUbuntuAsync(CancellationToken token)
    {
        string index = await GetText(UbuntuIndex, token);
        var releases = Regex.Matches(index, "href=[\\\"']([0-9]{2}\\.[0-9]{2})/[\\\"']", RegexOptions.IgnoreCase).Cast<Match>().Select(x => x.Groups[1].Value).Distinct().OrderByDescending(x => int.Parse(x[..2]) * 100 + int.Parse(x[3..])).ToArray();
        foreach (string release in releases)
        {
            string baseUrl = UbuntuIndex + release + "/";
            string sums;
            try { sums = await GetText(baseUrl + "SHA256SUMS", token); } catch (HttpRequestException) { continue; }
            var image = Regex.Matches(sums, @"(?m)^([a-fA-F0-9]{64})\s+\*?(ubuntu-[0-9.]+-desktop-amd64\.iso)$")
                .Cast<Match>().OrderByDescending(x => x.Groups[2].Value, StringComparer.Ordinal).FirstOrDefault();
            if (image is null) continue;
            string file = image.Groups[2].Value;
            return [new("ubuntu", "Ubuntu", release + " Desktop", "GNOME", "x86_64", baseUrl + file, baseUrl + "SHA256SUMS", image.Groups[1].Value.ToLowerInvariant(), null, file,
                "https://ubuntu.com/download/desktop", false, 2, 4096, 256, Graphics.Qxl, 30)];
        }
        throw new InvalidDataException("No Ubuntu desktop ISO was found in the official releases index.");
    }
    private static async Task<IsoOffer[]> DiscoverFedoraAsync(CancellationToken token)
    {
        string html = await GetText(FedoraPage, token);
        var match = Regex.Matches(html, @"https://download\.fedoraproject\.org/pub/fedora/linux/releases/[0-9]+/Workstation/x86_64/iso/Fedora-Workstation-[^<> ]+\.iso", RegexOptions.IgnoreCase)
            .Cast<Match>().FirstOrDefault();
        if (match is null) throw new InvalidDataException("Fedora's official Workstation page did not expose a stable x86_64 ISO URL.");
        string url = WebUtility.HtmlDecode(match.Value);
        string file = Path.GetFileName(new Uri(url).AbsolutePath);
        var checksumLink = Regex.Matches(html, @"https?://[^<> ]+CHECKSUM", RegexOptions.IgnoreCase).Cast<Match>().FirstOrDefault();
        if (checksumLink is null) throw new InvalidDataException("Fedora's official page did not expose a checksum link.");
        string sumUrl = WebUtility.HtmlDecode(checksumLink.Value);
        string sums = await GetText(sumUrl, token);
        var sum = Regex.Match(sums, @"(?i)\b([a-f0-9]{64})\s+\*?" + Regex.Escape(file));
        if (!sum.Success) throw new InvalidDataException("Fedora official checksum file did not contain the discovered ISO.");
        return [new("fedora", "Fedora", Regex.Match(file, @"Fedora-Workstation-([0-9]+)").Groups[1].Value + " Workstation", "GNOME", "x86_64", url, sumUrl, sum.Groups[1].Value.ToLowerInvariant(), null, file,
            "https://fedoraproject.org/workstation/", false, 2, 4096, 256, Graphics.Qxl, 40)];
    }
    private static async Task<IsoOffer[]> DiscoverMintAsync(CancellationToken token)
    {
        const string page = "https://linuxmint.com/download.php";
        string html = await GetText(page, token);
        var id = Regex.Match(html, @"edition\.php\?id=([0-9]+)", RegexOptions.IgnoreCase);
        if (!id.Success) throw new InvalidDataException("The official Mint download page did not expose its latest edition link.");
        string edition = await GetText("https://linuxmint.com/edition.php?id=" + id.Groups[1].Value, token);
        string version = Regex.Match(edition, @"Linux Mint\s+([0-9]+(?:\.[0-9]+)*)", RegexOptions.IgnoreCase).Groups[1].Value;
        if (version.Length == 0) throw new InvalidDataException("The official Mint edition page did not expose a version.");
        var isoMatches = Regex.Matches(edition, @"https://[^<> ]+/linuxmint-[0-9.]+-(?:xfce|cinnamon|mate)-64bit\.iso", RegexOptions.IgnoreCase).Cast<Match>().ToArray();
        var sumMatch = Regex.Matches(edition, @"https://[^<> ]+/sha256sum\.txt", RegexOptions.IgnoreCase).Cast<Match>().FirstOrDefault();
        if (isoMatches.Length == 0 || sumMatch is null) throw new InvalidDataException("The official Mint page did not expose desktop ISOs and a checksum manifest.");
        string sumUrl = WebUtility.HtmlDecode(sumMatch.Value);
        string sums = await GetText(sumUrl, token);
        var found = new List<IsoOffer>();
        foreach (Match iso in isoMatches)
        {
            string url = WebUtility.HtmlDecode(iso.Value), file = Path.GetFileName(new Uri(url).AbsolutePath);
            string editionName = Regex.Match(file, @"-(xfce|cinnamon|mate)-64bit", RegexOptions.IgnoreCase).Groups[1].Value;
            string desktop = editionName.Equals("xfce", StringComparison.OrdinalIgnoreCase) ? "XFCE" : char.ToUpperInvariant(editionName[0]) + editionName[1..];
            var sum = Regex.Match(sums, @"(?im)^([a-f0-9]{64})\s+\*?" + Regex.Escape(file) + @"\s*$");
            if (!sum.Success) continue;
            int ram = desktop == "Cinnamon" ? 4096 : 3072;
            found.Add(new("mint-" + desktop.ToLowerInvariant(), "Linux Mint", version + " " + desktop, desktop, "x86_64", url, sumUrl,
                sum.Groups[1].Value.ToLowerInvariant(), null, file, "https://linuxmint.com/download.php", false, 2, ram, 128, Graphics.Qxl, 30));
        }
        if (found.Count == 0) throw new InvalidDataException("Mint checksum manifest did not include a supported desktop image.");
        return found.ToArray();
    }

    public void SetStorageDirectory(string path)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(full);
        StorageDirectory = full;
        lock (sync) SaveState();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public IsoProgress ImportIso(string path, string distro = "Imported ISO")
    {
        string full = Path.GetFullPath(path);
        if (!File.Exists(full) || !full.EndsWith(".iso", StringComparison.OrdinalIgnoreCase)) throw new FileNotFoundException("Choose an existing ISO file.", full);
        var info = new FileInfo(full);
        var record = new IsoProgress(Guid.NewGuid().ToString("N"), "imported", distro, info.Name, full,
            IsoDownloadStatus.Complete, IsoVerification.Unverified, info.Length, info.Length, 0, DateTimeOffset.UtcNow,
            "No publisher checksum was supplied for this imported file.");
        lock (sync) { downloads.Add(record); SaveState(); }
        Changed?.Invoke(this, EventArgs.Empty);
        return record;
    }

    public IsoProgress Queue(IsoOffer offer)
    {
        if (string.IsNullOrWhiteSpace(offer.Url) || !Uri.TryCreate(offer.Url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("This release has no validated official HTTPS download URL. Refresh the catalog first.");
        if (string.IsNullOrWhiteSpace(offer.Sha256) || offer.Sha256.Length != 64 || !offer.Sha256.All(Uri.IsHexDigit))
            throw new InvalidDataException("The official checksum is unavailable. SandManager will not queue an unverified remote download.");
        lock (sync)
        {
            var existing = downloads.FirstOrDefault(x => x.OfferId == offer.Id && x.Verification != IsoVerification.Failed);
            if (existing is not null) return existing;
            string target = Path.Combine(StorageDirectory, offer.FileName);
            if (File.Exists(target))
            {
                using var existingStream = File.OpenRead(target);
                string actual = Convert.ToHexString(SHA256.HashData(existingStream)).ToLowerInvariant();
                var status = new IsoProgress(Guid.NewGuid().ToString("N"), offer.Id, offer.Distribution, offer.FileName, target, IsoDownloadStatus.Complete,
                    actual == offer.Sha256 ? IsoVerification.Verified : IsoVerification.Failed, new FileInfo(target).Length, new FileInfo(target).Length,
                    0, DateTimeOffset.UtcNow, actual == offer.Sha256 ? null : "Existing file SHA-256 did not match the official manifest.");
                downloads.Add(status); SaveState(); Changed?.Invoke(this, EventArgs.Empty); return status;
            }
            var partial = target + ".part";
            long downloaded = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            var item = new IsoProgress(Guid.NewGuid().ToString("N"), offer.Id, offer.Distribution, offer.FileName, target,
                IsoDownloadStatus.Queued, IsoVerification.Unverified, downloaded, offer.SizeBytes, 0, DateTimeOffset.UtcNow);
            downloads.Add(item); SaveState(); Changed?.Invoke(this, EventArgs.Empty);
            _ = RunQueueAsync();
            return item;
        }
    }

    public void Pause(string id) => Stop(id, "pause");
    public void Cancel(string id) => Stop(id, "cancel");
    private void Stop(string id, string reason)
    {
        lock (sync)
        {
            var item = downloads.FirstOrDefault(x => x.Id == id);
            if (item is null) return;
            if (item.Status == IsoDownloadStatus.Queued)
            {
                Update(item with { Status = reason == "pause" ? IsoDownloadStatus.Paused : IsoDownloadStatus.Canceled });
                return;
            }
            if (running.TryGetValue(id, out var cts)) { stopReason[id] = reason; cts.Cancel(); }
        }
    }
    public void Resume(string id)
    {
        lock (sync)
        {
            var item = downloads.FirstOrDefault(x => x.Id == id);
            if (item is null || item.Status is not (IsoDownloadStatus.Paused or IsoDownloadStatus.Canceled or IsoDownloadStatus.Failed)) return;
            Update(item with { Status = IsoDownloadStatus.Queued, Error = null });
        }
        _ = RunQueueAsync();
    }
    public void Retry(string id) => Resume(id);
    public void DeleteIso(string id)
    {
        lock (sync)
        {
            var item = downloads.FirstOrDefault(x => x.Id == id);
            if (item is null || running.ContainsKey(id)) return;
            if (item.OfferId == "imported") { downloads.Remove(item); SaveState(); Changed?.Invoke(this, EventArgs.Empty); return; }
            if (File.Exists(item.Path)) File.Delete(item.Path);
            string partial = item.Path + ".part";
            if (File.Exists(partial)) File.Delete(partial);
            downloads.Remove(item); SaveState();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
    private void Update(IsoProgress item)
    {
        int i = downloads.FindIndex(x => x.Id == item.Id);
        if (i >= 0) downloads[i] = item;
        SaveState(); Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task RunQueueAsync()
    {
        await gate.WaitAsync();
        try
        {
            while (true)
            {
                IsoProgress? item; IsoOffer? offer;
                lock (sync)
                {
                    item = downloads.FirstOrDefault(x => x.Status == IsoDownloadStatus.Queued);
                    if (item is null) return;
                    offer = offers.FirstOrDefault(x => x.Id == item.OfferId);
                    if (offer is null) { Update(item with { Status = IsoDownloadStatus.Failed, Error = "Release metadata disappeared. Refresh the catalog and retry." }); continue; }
                    var drive = new DriveInfo(Path.GetPathRoot(item.Path)!);
                    if (offer.SizeBytes is long expected && drive.AvailableFreeSpace < Math.Max(0, expected - item.DownloadedBytes) + 256L * 1024 * 1024)
                    { Update(item with { Status = IsoDownloadStatus.Failed, Error = "Not enough free storage for this ISO and safety margin." }); continue; }
                    var cts = new CancellationTokenSource(); running[item.Id] = cts; speedEpoch[item.Id] = DateTimeOffset.UtcNow; speedBytes[item.Id] = item.DownloadedBytes;
                    Update(item with { Status = IsoDownloadStatus.Downloading, TotalBytes = offer.SizeBytes ?? item.TotalBytes, Error = null });
                }
                await DownloadOneAsync(item, offer);
            }
        }
        finally { gate.Release(); }
    }

    private async Task DownloadOneAsync(IsoProgress item, IsoOffer offer)
    {
        CancellationToken token;
        lock (sync) token = running[item.Id].Token;
        string partial = item.Path + ".part";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(item.Path)!);
            long start = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            using var request = new HttpRequestMessage(HttpMethod.Get, offer.Url);
            if (start > 0) request.Headers.Range = new RangeHeaderValue(start, null);
            using var firstResponse = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            // Some mirrors reject ranges rather than ignoring them. Retry from zero,
            // retaining the partial file until the full response has been accepted.
            using var fallbackRequest = firstResponse.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && start > 0
                ? new HttpRequestMessage(HttpMethod.Get, offer.Url) : null;
            using var fallbackResponse = fallbackRequest is null ? null : await Http.SendAsync(fallbackRequest, HttpCompletionOption.ResponseHeadersRead, token);
            var response = fallbackResponse ?? firstResponse;
            response.EnsureSuccessStatusCode();
            bool append = start > 0 && response.StatusCode == HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == start;
            if (start > 0 && !append) start = 0;
            long? total = offer.SizeBytes ?? (response.Content.Headers.ContentLength is long length ? start + length : null);
            using (var input = await response.Content.ReadAsStreamAsync(token))
            using (var output = new FileStream(partial, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1024 * 1024, true))
            {
                byte[] buffer = new byte[1024 * 1024]; int read;
                long downloaded = append ? start : 0;
                while ((read = await input.ReadAsync(buffer, token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), token); downloaded += read;
                    var now = DateTimeOffset.UtcNow; double speed = 0;
                    lock (sync)
                    {
                        if ((now - speedEpoch[item.Id]).TotalSeconds >= .6)
                        {
                            speed = (downloaded - speedBytes[item.Id]) / Math.Max(.001, (now - speedEpoch[item.Id]).TotalSeconds);
                            speedEpoch[item.Id] = now; speedBytes[item.Id] = downloaded;
                        }
                        int index = downloads.FindIndex(x => x.Id == item.Id);
                        if (index >= 0) downloads[index] = downloads[index] with { DownloadedBytes = downloaded, TotalBytes = total, BytesPerSecond = speed, Updated = now };
                    }
                    Changed?.Invoke(this, EventArgs.Empty);
                }
                await output.FlushAsync(token); output.Flush(true);
            }
            string actual;
            await using (var stream = File.OpenRead(partial)) actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).ToLowerInvariant();
            bool valid = actual.Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase);
            if (valid) File.Move(partial, item.Path, true);
            else File.Move(partial, item.Path + ".failed.iso", true);
            lock (sync)
            {
                string finalPath = valid ? item.Path : item.Path + ".failed.iso";
                Update(downloads.First(x => x.Id == item.Id) with { Path = finalPath, Status = valid ? IsoDownloadStatus.Complete : IsoDownloadStatus.Failed,
                    Verification = valid ? IsoVerification.Verified : IsoVerification.Failed, Error = valid ? null : "Downloaded SHA-256 did not match the publisher manifest. This ISO is blocked from VM creation." });
            }
        }
        catch (OperationCanceledException)
        {
            lock (sync)
            {
                string reason = stopReason.Remove(item.Id, out var found) ? found : "pause";
                var current = downloads.First(x => x.Id == item.Id);
                long size = File.Exists(partial) ? new FileInfo(partial).Length : current.DownloadedBytes;
                running.Remove(item.Id); speedEpoch.Remove(item.Id); speedBytes.Remove(item.Id);
                Update(current with { Status = reason == "cancel" ? IsoDownloadStatus.Canceled : IsoDownloadStatus.Paused, DownloadedBytes = size, BytesPerSecond = 0 });
            }
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or CryptographicException or InvalidDataException)
        {
            lock (sync)
            {
                var current = downloads.First(x => x.Id == item.Id);
                running.Remove(item.Id); speedEpoch.Remove(item.Id); speedBytes.Remove(item.Id);
                Update(current with { Status = IsoDownloadStatus.Failed, BytesPerSecond = 0, Error = ex.Message });
            }
            return;
        }
        lock (sync) { running.Remove(item.Id); speedEpoch.Remove(item.Id); speedBytes.Remove(item.Id); }
    }
}
