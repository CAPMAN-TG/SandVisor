using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SandVisor;

public enum Graphics { Qxl, Standard, Virtio2D, Virgl }
public enum Firmware { Bios, Uefi }
public enum Accelerator { Whpx, Tcg }
public enum Network { Offline, Nat }

public sealed record Settings(
    int Cpu = 1, int Memory = 512, int Video = 128, int DiskGiB = 12,
    Graphics Graphics = Graphics.Qxl, Firmware Firmware = Firmware.Bios,
    Accelerator Accelerator = Accelerator.Whpx, Network Network = Network.Offline,
    string? Iso = null, bool BootIso = false)
{
    public static readonly int[] VideoSizes = [128,256,512,1024,2048,4096];
    public string VideoTitle => Graphics switch {
        Graphics.Qxl => "QXL surface RAM", Graphics.Virgl => "QXL surface RAM", Graphics.Virtio2D => "VirtIO 2D budget", _ => "VGA framebuffer" };
    public string GpuName => Graphics switch {
        Graphics.Qxl => "QXL", Graphics.Virgl => "QXL + VirGL", Graphics.Virtio2D => "VirtIO 2D", _ => "Standard VGA" };
    public string EngineName => Accelerator == Accelerator.Whpx ? "WHPX" : "TCG software";
    public static Settings Profile(bool desktop) => desktop ? new(4,4096,512,48) : new(2,2048,128,24);
    public void Check(bool launching = false) {
        if (!Enum.IsDefined(Graphics) || !Enum.IsDefined(Firmware) || !Enum.IsDefined(Network) || !Enum.IsDefined(Accelerator))
            throw new InvalidDataException("Unrecognized virtual hardware.");
        if (Cpu is < 1 or > 64 || Cpu > Environment.ProcessorCount)
            throw new InvalidDataException($"Choose 1 to {Math.Min(64,Environment.ProcessorCount)} virtual CPUs.");
        if (Memory is < 256 or > 131072 || Memory % 64 != 0)
            throw new InvalidDataException("Choose 256–131072 MiB of RAM in 64 MiB steps.");
        if (!VideoSizes.Contains(Video) || (Graphics == Graphics.Standard && Video > 512))
            throw new InvalidDataException("Choose a supported graphics allocation. Standard VGA supports up to 512 MiB.");
        if (DiskGiB is < 1 or > 2048) throw new InvalidDataException("Choose a disk size of 1–2048 GiB.");
        if (BootIso && Iso is null) throw new InvalidDataException("Attach an ISO or boot from the virtual disk.");
        if (Iso != null && (!Path.IsPathFullyQualified(Iso) || !Iso.EndsWith(".iso",StringComparison.OrdinalIgnoreCase) ||
            Iso.Length < 4 || Iso[1] != ':' || Iso[2] != '\\' || Iso.AsSpan(2).Contains(':')))
            throw new InvalidDataException("Choose a local ISO file using its full Windows path.");
        if (!launching) return;
        if (Iso!=null) {
            var source=new DriveInfo(Path.GetPathRoot(Iso)!);
            if(source.DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))
                throw new InvalidDataException("Select local ISO media.");
            if(!File.Exists(Iso))throw new FileNotFoundException("ISO not found. Attach a new one or eject it.", Iso);
            if(File.GetAttributes(Iso).HasFlag(FileAttributes.ReparsePoint))throw new InvalidDataException("Choose an ISO stored locally without a link.");
        }
        var (ram,commit)=Host.Memory();
        var reserve=Memory+Video+384;
        if(commit < reserve+768)
            throw new InvalidOperationException($"Windows has {commit:N0} MiB of free commit. This configuration needs more headroom. Reduce RAM or video memory.");
        if(ram < Math.Min(Memory,1024)+256)
            throw new InvalidOperationException($"Only {ram:N0} MiB of RAM is available. Free some memory or choose a smaller guest.");
        if(Accelerator==Accelerator.Whpx && !Host.WHpx)
            throw new InvalidOperationException("Windows Hypervisor Platform is unavailable. Choose TCG for software execution.");
    }
}
public sealed record Checkpoint(Guid Slot,string Label,DateTimeOffset When,Settings Settings);
public sealed record Machine(Guid Id, string Name, Guid Active, DateTimeOffset Created, Settings Settings, Checkpoint[] Snapshots, int Revision = 1,bool Lab=false)
{
    public string Key => Id.ToString("N");
}
public static class Host {
    [StructLayout(LayoutKind.Sequential)]
    private struct Mem {
        public uint Length,Load;
        public ulong Total,Available,TotalPage,AvailablePage,TotalVirtual,AvailableVirtual,Extended;
    }
    [DllImport("kernel32")] private static extern bool GlobalMemoryStatusEx(ref Mem m);
    [DllImport("WinHvPlatform.dll")] private static extern int WHvGetCapability(int code,out int value,int size,out int written);
    public static bool WHpx { get {
        try {return WHvGetCapability(0,out int value,4,out _)==0 && value!=0;}
        catch(DllNotFoundException){return false;}
        catch(EntryPointNotFoundException){return false;}
    }}
    static Mem ReadMemory(){
        Mem m=new(){Length=(uint)Marshal.SizeOf<Mem>()};
        if(!GlobalMemoryStatusEx(ref m))throw new InvalidOperationException("Cannot read Windows memory status.");
        return m;
    }
    public static (long Ram,long Commit) Memory(){
        var m=ReadMemory();
        return ((long)(m.Available>>20),(long)(m.AvailablePage>>20));
    }
    public static long TotalRam => (long)(ReadMemory().Total>>20);
    public static string Processor => Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",null)?.ToString()?.Trim()??"x64";
}
