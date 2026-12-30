using Microsoft.Win32;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SandVisor.Desktop;

public partial class SandManagerWindow : Window
{
    public event Action<string, IsoOffer?, bool>? CreateRequested;
    private readonly SandManagerService service;
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1000) };
    private readonly Dictionary<string, string> selectedEditions = new(StringComparer.OrdinalIgnoreCase);
    private string catalogFingerprint = "";
    private sealed record OfferRow(IsoOffer Offer, string Logo, string Result, string Recommended, string Size, string? IsoPath, string Details)
    {
        public string EditionLabel => Offer.Desktop + (Offer.CompatibilityConfirmed ? "  ·  Tested" : "  ·  Untested / unconfirmed");
    }
    private sealed record DownloadRow(IsoProgress Item, string DisplaySize, string Percent, string Speed, string Eta, double Progress, bool Indeterminate);
    private Brush Theme(string key) => (Brush)FindResource(key);

    public SandManagerWindow(SandManagerService service)
    {
        this.service = service;
        InitializeComponent();
        DesktopFilter.ItemsSource = new[] { "Any desktop", "XFCE", "GNOME", "KDE Plasma", "Cinnamon", "LXDE", "LXQt", "MATE", "IceWM", "Trinity", "Labwc (Wayland)", "Openbox", "Fluxbox" };
        DesktopFilter.SelectedIndex = 0;
        StatusFilter.ItemsSource = new[] { "Any status", "Confirmed to work", "Not yet confirmed" };
        StatusFilter.SelectedIndex = 0;
        MemoryFilter.ItemsSource = new[] { "Any RAM", "Up to 1 GiB", "1–2 GiB", "2–4 GiB", "4 GiB+" };
        MemoryFilter.SelectedIndex = 0;
        timer.Tick += (_, _) => Render();
        timer.Start();
        // Download progress arrives per chunk; the timer coalesces those updates so a fast
        // transfer cannot enqueue a full catalog rebuild for every MiB written.
        Closed += (_, _) => timer.Stop();
        Render();
    }
    private void Render()
    {
        if (!IsLoaded) return;
        StorageText.Text = $"ISO storage · {service.StorageDirectory}   ·   {DriveSpace(service.StorageDirectory)} free";
        var all = service.Offers.Select(offer =>
        {
            var completed = service.Downloads.FirstOrDefault(d => d.OfferId == offer.Id && d.Status == IsoDownloadStatus.Complete && d.Verification != IsoVerification.Failed && File.Exists(d.Path));
            var test = service.Compatibility.FirstOrDefault(x => x.Distribution.Equals(offer.Distribution, StringComparison.OrdinalIgnoreCase) && x.Desktop.Equals(offer.Desktop, StringComparison.OrdinalIgnoreCase) && VersionMatches(x.Version, offer.Version));
            string result = test?.Result == CompatibilityResult.PassedLiveBoot ? $"Tested · live desktop passed {test.TestDate:yyyy-MM-dd}" : test?.Result == CompatibilityResult.Unconfirmed ? "Unconfirmed · live desktop not reached" : "Untested · this release and desktop";
            string details = test is null ? "" : string.Join("  ·  ", test.KnownIssues);
            return new OfferRow(offer, Monogram(offer.Distribution), result,
                $"{offer.Cpu} vCPU · {offer.MemoryMiB:N0} MiB RAM · {offer.VideoMiB:N0} MiB {offer.Graphics} · {offer.DiskGiB} GiB disk",
                offer.SizeBytes is long size ? Human(size) : "Size reported by server on download", completed?.Path, details);
        }).Where(Matches).ToArray();
        var groups = all.GroupBy(x => x.Offer.Distribution, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderByDescending(x => x.Offer.Url.Length > 0).ThenBy(x => x.Offer.Desktop).ThenByDescending(x => x.Offer.Version).ToArray()).ToArray();
        var yes = groups.Where(g => g.Any(x => x.Offer.CompatibilityConfirmed)).ToArray();
        var no = groups.Where(g => !g.Any(x => x.Offer.CompatibilityConfirmed)).ToArray();
        string fingerprint = System.Text.Json.JsonSerializer.Serialize(all);
        if (fingerprint != catalogFingerprint)
        {
            catalogFingerprint = fingerprint;
            ConfirmedItems.ItemsSource = yes.Select(BuildOfferGroup).ToArray();
            UnconfirmedItems.ItemsSource = no.Select(BuildOfferGroup).ToArray();
            ConfirmedCount.Text = yes.Sum(g => g.Count(x => x.Offer.CompatibilityConfirmed)) + " tested configurations · " + yes.Length + " distributions";
            UnconfirmedCount.Text = no.Sum(g => g.Length) + " configurations · " + no.Length + " distributions";
        }
        var rows = service.Downloads.OrderByDescending(x => x.Updated).Select(x => new DownloadRow(x,
            x.TotalBytes is long total ? $"{Human(x.DownloadedBytes)} of {Human(total)}" : $"{Human(x.DownloadedBytes)} downloaded · size unknown",
            x.Percent is double p ? p.ToString("N1") + "%" : "Size unknown",
            x.BytesPerSecond > 0 ? Human((long)x.BytesPerSecond) + "/s" : x.Status == IsoDownloadStatus.Downloading ? "Waiting for data" : "—",
            x.Remaining is TimeSpan eta ? "About " + Eta(eta) + " left" : "—",
            x.Percent ?? 0, x.Percent is null)).ToArray();
        DownloadItems.ItemsSource = rows.Select(BuildDownloadCard).ToArray();
        EmptyDownloads.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        QueueCount.Text = rows.Length == 0 ? "" : rows.Length + (rows.Length == 1 ? " item" : " items");
        int active = rows.Count(x => x.Item.Status is IsoDownloadStatus.Downloading or IsoDownloadStatus.Queued);
        DownloadsButton.Content = DownloadsPanel.Visibility == Visibility.Visible ? "← Catalog" : active > 0 ? $"Downloads ({active})" : "Downloads";
    }
    private static string DriveSpace(string path)
    {
        try { return Human(new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace); }
        catch { return "unavailable"; }
    }
    private static string Human(long size) => size switch
    {
        >= 1073741824 => $"{size / 1073741824.0:N1} GiB", >= 1048576 => $"{size / 1048576.0:N0} MiB", _ => $"{size / 1024.0:N0} KiB"
    };
    private static bool VersionMatches(string tested, string offered)
    {
        var a = System.Text.RegularExpressions.Regex.Match(tested, @"\d+(?:\.\d+)*").Value.Split('.');
        var b = System.Text.RegularExpressions.Regex.Match(offered, @"\d+(?:\.\d+)*").Value.Split('.');
        if (a.Length == 0 || b.Length == 0 || a[0].Length == 0 || b[0].Length == 0) return false;
        int count = Math.Max(a.Length, b.Length);
        return Enumerable.Range(0, count).All(i => int.Parse(i < a.Length ? a[i] : "0") == int.Parse(i < b.Length ? b[i] : "0"));
    }
    private static string Eta(TimeSpan t) => t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m" : t.TotalMinutes >= 1 ? $"{t.Minutes}m {t.Seconds}s" : $"{t.Seconds}s";
    private static string Monogram(string name) => name switch
    {
        "Debian" => "debian", "Ubuntu" => "ubuntu", "Fedora" => "fedora", "Linux Mint" => "mint", "openSUSE Tumbleweed" => "suse",
        "MX Linux" => "MX", "antiX" => "antiX", "TrixiePup64" => "Pup", _ => string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => char.ToUpperInvariant(x[0])))
    };
    private bool Matches(OfferRow row)
    {
        string query = SearchBox.Text.Trim();
        var o = row.Offer;
        if (query.Length > 0 && !string.Join(' ', o.Distribution, o.Version, o.Desktop).Contains(query, StringComparison.OrdinalIgnoreCase)) return false;
        if (DesktopFilter.SelectedIndex > 0 && !o.Desktop.Equals(DesktopFilter.SelectedItem?.ToString(), StringComparison.OrdinalIgnoreCase)) return false;
        if (StatusFilter.SelectedIndex == 1 && !o.CompatibilityConfirmed || StatusFilter.SelectedIndex == 2 && o.CompatibilityConfirmed) return false;
        return MemoryFilter.SelectedIndex switch
        {
            1 => o.MemoryMiB <= 1024, 2 => o.MemoryMiB > 1024 && o.MemoryMiB <= 2048,
            3 => o.MemoryMiB > 2048 && o.MemoryMiB <= 4096, 4 => o.MemoryMiB > 4096, _ => true
        };
    }

    private Border BuildOfferCard(OfferRow row)
    {
        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 9), Padding = new Thickness(14) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var logo = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(11), Background = ColorFor(row.Offer.Distribution), VerticalAlignment = VerticalAlignment.Top };
        logo.Child = new TextBlock { Text = row.Logo, Foreground = Brushes.White, FontSize = row.Logo.Length > 5 ? 10 : 15, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(logo);
        var details = new StackPanel { Margin = new Thickness(8, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(new TextBlock { Text = row.Offer.Distribution, FontSize = 15, FontWeight = FontWeights.SemiBold });
        details.Children.Add(new TextBlock { Text = $"{row.Offer.Version}  ·  {row.Offer.Desktop}  ·  {row.Offer.Architecture}", Foreground = Theme("Sub"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0) });
        details.Children.Add(new TextBlock { Text = row.Result + "  ·  " + row.Size, Foreground = row.Offer.CompatibilityConfirmed ? Theme("Accent") : Theme("Sub"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0) });
        details.Children.Add(new TextBlock { Text = row.Recommended, Foreground = Theme("Sub"), FontSize = 11, Margin = new Thickness(0, 3, 0, 0) });
        if (row.Details.Length > 0) details.Children.Add(new TextBlock { Text = row.Details, Foreground = Theme("Sub"), FontSize = 11, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(details, 1); grid.Children.Add(details);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var download = new Button { Content = row.Offer.Url.Length > 0 ? "Download" : "Refresh to discover", Tag = row.Offer, IsEnabled = row.Offer.Url.Length > 0, Margin = new Thickness(0, 0, 7, 0), MinWidth = 115 };
        download.Click += DownloadOffer;
        var create = new Button { Content = "Create VM", Tag = row, IsEnabled = row.IsoPath is not null, Background = (Brush)FindResource("Mint"), BorderBrush = (Brush)FindResource("Mint"), Foreground = Hue("#0C2B36"), MinWidth = 105 };
        create.Click += CreateFromOffer;
        actions.Children.Add(download); actions.Children.Add(create);
        Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        card.Child = grid; return card;
    }
    private Border BuildOfferGroup(OfferRow[] rows)
    {
        var chosen = selectedEditions.TryGetValue(rows[0].Offer.Distribution, out var selectedId)
            ? rows.FirstOrDefault(x => x.Offer.Id == selectedId) ?? rows[0]
            : rows.FirstOrDefault(x => x.Offer.Url.Length > 0) ?? rows[0];
        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(16, 14, 16, 14) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var badge = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(13), Background = ColorFor(chosen.Offer.Distribution), VerticalAlignment = VerticalAlignment.Top };
        badge.Child = new TextBlock { Text = chosen.Logo, Foreground = Brushes.White, FontSize = chosen.Logo.Length > 5 ? 10 : 15, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(badge);
        var details = new StackPanel { Margin = new Thickness(8, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(new TextBlock { Text = chosen.Offer.Distribution, FontSize = 16, FontWeight = FontWeights.SemiBold });
        details.Children.Add(new TextBlock { Tag = "version", Text = chosen.Offer.Version + "  ·  " + chosen.Offer.Architecture, Foreground = Theme("Sub"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0) });
        var desktop = new ComboBox { ItemsSource = rows, DisplayMemberPath = "EditionLabel", MinWidth = 240, MaxWidth = 330, Height = 36, Margin = new Thickness(0, 8, 0, 2), SelectedItem = chosen, ToolTip = "Select a desktop edition. Untested editions have not been confirmed for this release." };
        var label = new TextBlock { Text = "DESKTOP ENVIRONMENT", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Theme("Sub"), Margin = new Thickness(0, 6, 0, -5) };
        details.Children.Add(label); details.Children.Add(desktop);
        Grid.SetColumn(details, 1); grid.Children.Add(details);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var download = new Button { Content = "Download", MinWidth = 105, Margin = new Thickness(0, 0, 7, 0) };
        download.Click += DownloadOffer;
        var create = new Button { Content = "Create VM", MinWidth = 98, Background = (Brush)FindResource("Mint"), BorderBrush = (Brush)FindResource("Mint"), Foreground = Hue("#0C2B36") };
        desktop.SelectionChanged += (_, _) =>
        {
            if (desktop.SelectedItem is OfferRow selected) { selectedEditions[selected.Offer.Distribution] = selected.Offer.Id; UpdateEdition(selected, details, download, create); }
        };
        create.Click += (_, _) => { if (create.Tag is OfferRow item && item.IsoPath is not null) CreateRequested?.Invoke(item.IsoPath, item.Offer, BootAfterCreationCheck.IsChecked == true); };
        actions.Children.Add(download); actions.Children.Add(create); Grid.SetColumn(actions, 2); grid.Children.Add(actions);
        card.Child = grid;
        UpdateEdition(chosen, details, download, create);
        desktop.SelectedItem = chosen;
        return card;
    }
    private void UpdateEdition(OfferRow row, StackPanel details, Button download, Button create)
    {
        download.Tag = row.Offer; download.Content = row.Offer.Url.Length > 0 ? "Download" : "No direct source"; download.IsEnabled = row.Offer.Url.Length > 0;
        create.Tag = row; create.IsEnabled = row.IsoPath is not null;
        details.Children.OfType<TextBlock>().First(x => Equals(x.Tag, "version")).Text = row.Offer.Version + "  ·  " + row.Offer.Architecture;
        foreach (var block in details.Children.OfType<TextBlock>().Where(x => x.Tag is string tag && tag == "edition").ToArray()) details.Children.Remove(block);
        int at = details.Children.IndexOf(details.Children.OfType<ComboBox>().First());
        var status = new TextBlock { Tag = "edition", Text = row.Result + "  ·  " + row.Size, Foreground = row.Offer.CompatibilityConfirmed ? Theme("Accent") : Hue("#A56817"), FontWeight = FontWeights.SemiBold, FontSize = 12, Margin = new Thickness(0, 7, 0, 0), TextWrapping = TextWrapping.Wrap };
        var recommendation = new TextBlock { Tag = "edition", Text = row.Recommended, Foreground = Theme("Sub"), FontSize = 11, Margin = new Thickness(0, 4, 0, 0) };
        details.Children.Insert(at + 1, status); details.Children.Insert(at + 2, recommendation);
        if (row.Details.Length > 0) details.Children.Insert(at + 3, new TextBlock { Tag = "edition", Text = row.Details, Foreground = Theme("Sub"), FontSize = 11, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
    }
    private static Brush ColorFor(string name) => Hue(name switch
    {
        "Debian" => "#C43B59", "Ubuntu" => "#D85D37", "Fedora" => "#3978B8", "Linux Mint" => "#4E9560", "openSUSE Tumbleweed" => "#5E9D45",
        "MX Linux" => "#2F6795", "antiX" => "#4F856F", "Manjaro" => "#45A870", _ => "#4B6685"
    });
    private static Brush Hue(string hex) => (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    private Border BuildDownloadCard(DownloadRow row)
    {
        var card = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 9), Padding = new Thickness(14) };
        var root = new StackPanel();
        var top = new DockPanel();
        var actionBox = new StackPanel { Orientation = Orientation.Horizontal };
        Button Add(string text, Action click)
        {
            var b = new Button { Content = text, MinHeight = 30, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 5, 0), Tag = row.Item };
            b.Click += (_, _) => click(); actionBox.Children.Add(b); return b;
        }
        switch (row.Item.Status)
        {
            case IsoDownloadStatus.Queued: case IsoDownloadStatus.Downloading: Add("Pause", () => service.Pause(row.Item.Id)); Add("Stop", () => service.Cancel(row.Item.Id)); break;
            case IsoDownloadStatus.Paused: case IsoDownloadStatus.Canceled: Add("Resume", () => service.Resume(row.Item.Id)); break;
            case IsoDownloadStatus.Failed: Add("Retry", () => service.Retry(row.Item.Id)); break;
        }
        if (row.Item.Status == IsoDownloadStatus.Complete && row.Item.Verification != IsoVerification.Failed)
        {
            Add("Create VM", () => CreateRequested?.Invoke(row.Item.Path, service.Offers.FirstOrDefault(x => x.Id == row.Item.OfferId), BootAfterCreationCheck.IsChecked == true));
            Add("Locate", () => Locate(row.Item.Path));
        }
        if (row.Item.Status is not (IsoDownloadStatus.Downloading or IsoDownloadStatus.Queued))
            Add(row.Item.OfferId == "imported" ? "Forget" : "Delete", () => ForgetOrDelete(row.Item));
        DockPanel.SetDock(actionBox, Dock.Right); top.Children.Add(actionBox);
        var title = new StackPanel();
        title.Children.Add(new TextBlock { Text = row.Item.FileName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        title.Children.Add(new TextBlock { Text = $"{row.Item.Distribution}  ·  {row.Item.Status}  ·  {row.Item.Verification}", Foreground = Theme("Sub"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0) });
        top.Children.Add(title); root.Children.Add(top);
        if (row.Item.Status is IsoDownloadStatus.Downloading or IsoDownloadStatus.Paused or IsoDownloadStatus.Queued)
        {
            var bar = new ProgressBar { Height = 7, Margin = new Thickness(0, 10, 0, 5), Minimum = 0, Maximum = 100, Value = row.Progress, IsIndeterminate = row.Indeterminate };
            root.Children.Add(bar);
        }
        root.Children.Add(new TextBlock { Text = row.Percent + "  ·  " + row.DisplaySize + "  ·  " + row.Speed + "  ·  " + row.Eta,
            Foreground = Theme("Sub"), FontSize = 11, Margin = new Thickness(0, 5, 0, 0), TextWrapping = TextWrapping.Wrap });
        root.Children.Add(new TextBlock { Text = row.Item.Error ?? row.Item.Path, Foreground = row.Item.Verification == IsoVerification.Failed ? Brushes.Firebrick : Theme("Sub"), FontSize = 11, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        card.Child = root; return card;
    }

    private void DownloadOffer(object sender, RoutedEventArgs e)
    {
        try
        {
            var offer = (IsoOffer)((Button)sender).Tag;
            var item = service.Queue(offer);
            StatusText.Text = item.Status == IsoDownloadStatus.Complete ? $"Existing ISO checked: {item.Verification}." : "ISO added to the sequential download queue.";
            Render();
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }
    private void ToggleDownloads(object sender, RoutedEventArgs e)
    {
        bool show = DownloadsPanel.Visibility != Visibility.Visible;
        DownloadsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        CatalogPanel.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ContentScroll.ScrollToTop();
        Render();
    }
    private void CreateFromOffer(object sender, RoutedEventArgs e)
    {
        var row = (OfferRow)((Button)sender).Tag;
        if (row.IsoPath is not null) CreateRequested?.Invoke(row.IsoPath, row.Offer, BootAfterCreationCheck.IsChecked == true);
    }
    private void ImportIso(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import an ISO file", Filter = "ISO images (*.iso)|*.iso", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try { service.ImportIso(dialog.FileName); StatusText.Text = "Imported ISO is marked unverified because it has no official checksum entry."; Render(); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }
    private void ChangeStorage(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose ISO storage directory", InitialDirectory = Directory.Exists(service.StorageDirectory) ? service.StorageDirectory : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        if (dialog.ShowDialog(this) != true) return;
        try { service.SetStorageDirectory(dialog.FolderName); Render(); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }
    private async void RefreshCatalog(object sender, RoutedEventArgs e)
    {
        RefreshButton.IsEnabled = false; StatusText.Text = "Checking official release indexes and checksum manifests…";
        try { await service.RefreshCatalogAsync(); StatusText.Text = "Official catalog refreshed. Release versions and checksums came from publisher indexes."; }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        finally { RefreshButton.IsEnabled = true; Render(); }
    }
    private void ForgetOrDelete(IsoProgress item)
    {
        try { service.DeleteIso(item.Id); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
        Render();
    }
    private static void Locate(string path)
    {
        if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true });
    }
    private void FilterChanged(object sender, TextChangedEventArgs e) { if (IsLoaded) Render(); }
    private void FilterSelectionChanged(object sender, SelectionChangedEventArgs e) { if (IsLoaded) Render(); }
}
