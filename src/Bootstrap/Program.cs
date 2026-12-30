using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;

static class Program
{
    const string QemuUrl = "https://qemu.weilnetz.de/w64/qemu-w64-setup-20261218.exe";
    const string QemuSha = "ce9e978ccf715a9cb987c7097ce7e99eb60567af771672eb215895943e89e3e0fa86dafa21394cd4dcfcb9b3f796515c43daa3dd1bef8983917bcc0466a6d2c8";
    const long QemuSize = 199224856;
    const string VarsUrl = "https://raw.githubusercontent.com/qemu/qemu/v10.2.0/pc-bios/edk2-i386-vars.fd.bz2";
    const string VarsSha = "5d2ac383371b408398accee7ec27c8c09ea5b74a0de0ceea6513388b15be5d1e";

    [STAThread] static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool portable = Path.GetFileNameWithoutExtension(Environment.ProcessPath!).Contains("portable", StringComparison.OrdinalIgnoreCase);
        string? archive = args.Length == 2 && args[0] == "--qemu-archive" ? Path.GetFullPath(args[1]) : null;
        Application.Run(new SetupWindow(portable, archive));
    }
    sealed class SetupWindow : Form
    {
        readonly bool portable;
        readonly string? localArchive;
        readonly TextBox destination = new() { Dock = DockStyle.Top, ReadOnly = true };
        readonly Label status = new() { Dock = DockStyle.Top, Height = 65, Text = "Downloads a verified QEMU engine (about 190 MiB). No drivers are installed." };
        readonly Button begin = new() { Dock = DockStyle.Bottom, Height = 38, Text = "Set up SandVisor" };
        readonly Button choose = new() { Dock = DockStyle.Top, Height = 34, Text = "Choose parent folder" };
        public SetupWindow(bool portable, string? localArchive)
        {
            this.portable = portable;
            this.localArchive = localArchive;
            Text = portable ? "SandVisor Portable" : "SandVisor Setup";
            Width = 570; Height = 255; StartPosition = FormStartPosition.CenterScreen;
            destination.Text = Path.Combine(portable ? Path.GetDirectoryName(Environment.ProcessPath!)! : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SandVisor");
            Controls.Add(status); Controls.Add(choose); Controls.Add(destination); Controls.Add(begin);
            choose.Click += (_, _) => { using var dialog = new FolderBrowserDialog { Description = "Select where to create a new SandVisor folder" }; if (dialog.ShowDialog(this) == DialogResult.OK) destination.Text = Path.Combine(dialog.SelectedPath, "SandVisor"); };
            begin.Click += async (_, _) => await Install();
        }
        async Task Install()
        {
            string target = destination.Text;
            if (Directory.Exists(target) || File.Exists(target)) { MessageBox.Show(this, "That SandVisor folder already exists. Choose a different parent folder to protect existing files."); return; }
            begin.Enabled = choose.Enabled = false;
            string staging = target + ".setup-" + Guid.NewGuid().ToString("N");
            try
            {
                Directory.CreateDirectory(staging);
                status.Text = "Preparing SandVisor…";
                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")!) ZipFile.ExtractToDirectory(stream, staging);
                string qemuArchive = Path.Combine(staging, "qemu-download.exe");
                status.Text = "Downloading QEMU from its publisher…";
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
                if (localArchive is null)
                    await DownloadQemu(http, qemuArchive, new Progress<long>(bytes => status.Text = $"Downloading QEMU from its publisher… {bytes / 1048576:N0} / {QemuSize / 1048576:N0} MiB"));
                else
                {
                    status.Text = "Copying the supplied QEMU package…";
                    await using var source = File.OpenRead(localArchive);
                    await using var dest = File.Create(qemuArchive);
                    await source.CopyToAsync(dest);
                }
                if (!await CheckHash(qemuArchive, QemuSha, true)) throw new InvalidDataException("The downloaded QEMU package failed SHA-512 verification.");
                status.Text = "Extracting the verified engine…";
                string engine = Path.Combine(staging, "runtime", "qemu"); Directory.CreateDirectory(engine);
                await Extract(Path.Combine(staging, "tools", "7z.exe"), qemuArchive, engine);
                File.Delete(qemuArchive);
                string varsArchive = Path.Combine(staging, "edk2-i386-vars.fd.bz2");
                await Download(http, VarsUrl, varsArchive);
                string varsDir = Path.Combine(staging, "vars"); Directory.CreateDirectory(varsDir);
                await Extract(Path.Combine(staging, "tools", "7z.exe"), varsArchive, varsDir);
                string varsFile = Path.Combine(varsDir, "edk2-i386-vars.fd");
                if (!await CheckHash(varsFile, VarsSha, false)) throw new InvalidDataException("The firmware template failed SHA-256 verification.");
                File.Copy(varsFile, Path.Combine(engine, "share", "edk2-i386-vars.fd"), true);
                Directory.Delete(varsDir, true); File.Delete(varsArchive);
                if (!File.Exists(Path.Combine(engine, "qemu-system-x86_64.exe"))) throw new InvalidDataException("The QEMU engine was not found in the downloaded package.");
                Directory.Move(staging, target);
                if (!portable)
                {
                    try { CreateShortcut(Path.Combine(target, "app", "SandVisor.exe")); }
                    catch (Exception ex) { MessageBox.Show(this, "SandVisor was installed, but a shortcut could not be created: " + ex.Message); }
                }
                status.Text = "Ready. Starting SandVisor…";
                Process.Start(new ProcessStartInfo(Path.Combine(target, "app", "SandVisor.exe")) { UseShellExecute = true });
                Close();
            }
            catch (Exception ex) { status.Text = "Setup did not finish. " + ex.Message; begin.Enabled = choose.Enabled = true; }
        }
        static async Task Download(HttpClient http, string url, string file, IProgress<long>? progress = null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token); response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token); await using var dest = File.Create(file);
            byte[] buffer = new byte[262144]; long total = 0, lastReported = 0; int read;
            while ((read = await source.ReadAsync(buffer, timeout.Token)) > 0)
            {
                await dest.WriteAsync(buffer.AsMemory(0, read), timeout.Token); total += read;
                if (total - lastReported >= 1048576) { progress?.Report(total); lastReported = total; }
            }
        }
        static async Task DownloadQemu(HttpClient http, string file, IProgress<long> progress)
        {
            const int chunkSize = 8 * 1024 * 1024;
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(20));
            async Task<byte[]> Chunk(long start)
            {
                long end = Math.Min(start + chunkSize, QemuSize) - 1;
                using var request = new HttpRequestMessage(HttpMethod.Get, QemuUrl);
                request.Headers.Range = new RangeHeaderValue(start, end);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.StatusCode != HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != start || response.Content.Headers.ContentRange?.To != end)
                    throw new IOException("The QEMU mirror did not honor a range request. Try again or supply a verified package with --qemu-archive.");
                byte[] data = await response.Content.ReadAsByteArrayAsync(timeout.Token);
                if (data.LongLength != end - start + 1) throw new IOException("The QEMU mirror returned an incomplete download chunk.");
                return data;
            }
            await using var output = File.Create(file);
            for (long offset = 0; offset < QemuSize; offset += 5L * chunkSize)
            {
                var starts = Enumerable.Range(0, 5).Select(i => offset + (long)i * chunkSize).Where(x => x < QemuSize).ToArray();
                var chunks = await Task.WhenAll(starts.Select(Chunk));
                foreach (var chunk in chunks) { await output.WriteAsync(chunk, timeout.Token); progress.Report(output.Length); }
            }
        }
        static async Task<bool> CheckHash(string file, string expected, bool sha512)
        {
            await using var input = File.OpenRead(file);
            byte[] hash = sha512 ? await SHA512.HashDataAsync(input) : await SHA256.HashDataAsync(input);
            return Convert.ToHexString(hash).Equals(expected, StringComparison.OrdinalIgnoreCase);
        }
        static async Task Extract(string exe, string archive, string output)
        {
            var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string arg in new[] { "x", archive, "-o" + output, "-y", "-bso0", "-bsp0" }) start.ArgumentList.Add(arg);
            using var process = Process.Start(start) ?? throw new IOException("Could not start the archive extractor.");
            await process.WaitForExitAsync(); if (process.ExitCode != 0) throw new IOException("Archive extraction failed.");
        }
        static void CreateShortcut(string executable)
        {
            string programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            Type shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows shortcut support is unavailable.");
            string path = Path.Combine(programs, "SandVisor.lnk");
            if (File.Exists(path)) throw new IOException("A SandVisor shortcut already exists; it was preserved.");
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(path);
            shortcut.TargetPath = executable; shortcut.WorkingDirectory = Path.GetDirectoryName(executable); shortcut.Save();
        }
    }
}
