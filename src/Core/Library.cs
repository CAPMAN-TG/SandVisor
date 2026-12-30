using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SandVisor;

/// <summary>Machine names are labels only. Directory and volume names come from GUIDs we create.</summary>
public sealed class Library
{
    public static readonly JsonSerializerOptions Json = new() {
        Converters = {new JsonStringEnumConverter()}, WriteIndented = true,
        PropertyNameCaseInsensitive=true
    };
    public string Root {get;}
    public string Engine => Path.Combine(Root,"runtime","qemu");
    public string Qemu => Path.Combine(Engine,"qemu-system-x86_64.exe");
    public string IntegratedIso => Path.Combine(Root,"media","SandVisor-Integrated.iso");
    public string InstallMedia => File.Exists(IntegratedIso)?IntegratedIso:LabIso;
    public string LabIso => Path.Combine(Root,"media","SandVisor-Linux.iso");
    private readonly string dataRoot;
    public string Machines => Path.Combine(dataRoot,"machines");
    public string Recycle => Path.Combine(dataRoot,"recycle");
    public static string Discover(){
        for(DirectoryInfo? d = new(AppContext.BaseDirectory); d!=null;d=d.Parent)
            if(File.Exists(Path.Combine(d.FullName,"SandVisor.root")))return d.FullName;
        throw new DirectoryNotFoundException("Keep the app, runtime and SandVisor.root in the same project.");
    }
    public Library(string? root=null,bool testing=false){
        Root=Path.GetFullPath(root??Discover());
        if(!File.Exists(Path.Combine(Root,"SandVisor.root")))throw new InvalidDataException("Missing SandVisor.root.");
        dataRoot=testing?Path.Combine(Root,".work","qa"):Root;
        CheckPath(Machines);
        CheckPath(Recycle);
        Directory.CreateDirectory(Machines);
        Directory.CreateDirectory(Recycle);
    }
    public static void RequireName(string name) {
        if(string.IsNullOrWhiteSpace(name) || name.Length>64 || name.Any(char.IsControl))
            throw new ArgumentException("Use a name with 1–64 printable characters.");
    }
    internal void CheckPath(string path){
        var absolute = Path.GetFullPath(path);
        var rel = Path.GetRelativePath(Root, absolute);
        if(Path.IsPathRooted(rel) || rel.Split(Path.DirectorySeparatorChar).Contains(".."))
            throw new InvalidDataException("Path outside this SandVisor library.");
        var p=Root;
        foreach(var segment in rel.Split(Path.DirectorySeparatorChar)){
            p=Path.Combine(p,segment);
            try { if(File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException("Linked storage is not supported: "+p); }
            catch(FileNotFoundException) {}
            catch(DirectoryNotFoundException) {}
        }
    }
    public string Folder(Guid id,bool trash=false){
        if(id==Guid.Empty)throw new ArgumentException("Missing VM ID.");
        var path=Path.Combine(trash?Recycle:Machines,id.ToString("N"));
        CheckPath(path);return path;
    }
    public string Slot(Guid id, Guid slot) {
        if(slot==Guid.Empty)throw new InvalidDataException("Invalid disk ID.");
        string path=Path.Combine(Folder(id),"volumes",slot.ToString("N"));
        CheckPath(path);return path;
    }
    public string Disk(Machine vm)=>Path.Combine(Slot(vm.Id,vm.Active),"system.qcow2");
    public string Vars(Machine vm)=>Path.Combine(Slot(vm.Id,vm.Active),"vars.fd");
    public long DiskBytes(Machine vm)=>new FileInfo(Disk(vm)).Length;
    internal FileStream Acquire(Guid id) {
        var p=Path.Combine(Root,".locks");
        CheckPath(p);Directory.CreateDirectory(p);
        p=Path.Combine(p,id.ToString("N")+".lock");
        CheckPath(p);
        try{return File.Open(p,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException ex){throw new IOException("This machine is busy. Shut it down or finish the other operation first.",ex);}
    }
    public bool IsLocked(Guid id){
        try{using var handle=Acquire(id);return false;}
        catch(IOException){return true;}
    }
    public Machine Read(Guid id,bool trash=false){
        var folder=Folder(id,trash);
        var path=Path.Combine(folder,"machine.json");
        var marker=Path.Combine(folder,".owned");
        CheckPath(path);CheckPath(marker);
        if(File.ReadAllText(marker)!=id.ToString("N"))throw new InvalidDataException("Unrecognized machine directory.");
        var m=JsonSerializer.Deserialize<Machine>(File.ReadAllBytes(path),Json);
        if(m==null || m.Id!=id || m.Revision<1 || m.Active==Guid.Empty || m.Settings==null || m.Snapshots==null ||
           m.Snapshots.Any(x=>x==null || x.Slot==m.Active || x.Slot==Guid.Empty || x.Settings==null) ||
           m.Snapshots.Select(x=>x.Slot).Distinct().Count()!=m.Snapshots.Length)
            throw new InvalidDataException("Invalid machine manifest.");
        RequireName(m.Name);
        foreach(var snap in m.Snapshots)RequireName(snap.Label);
        return m;
    }
    public List<string> Issues {get;}=[];
    public Machine[] List(bool trash=false){
        Issues.Clear();
        var items=new List<Machine>();
        foreach(var dir in Directory.EnumerateDirectories(trash?Recycle:Machines)){
            if(!Guid.TryParseExact(Path.GetFileName(dir),"N",out var id))continue;
            if(!File.Exists(Path.Combine(dir,"machine.json"))&&IsLocked(id))continue;
            try{items.Add(Read(id,trash));}
            catch(Exception ex) when(ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or ArgumentException){
                Issues.Add($"{Path.GetFileName(dir)}: {ex.Message}");
            }
        }
        return items.OrderBy(x=>x.Created).ToArray();
    }
    private void Save(Machine m){
        var path=Path.Combine(Folder(m.Id),"machine.json");
        CheckPath(path);
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        using(var f=File.Open(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            JsonSerializer.Serialize(f,m,Json);f.Flush(true);
        }
        File.Move(tmp,path,true);
    }

    internal static ProcessStartInfo StartInfo(string exe,string folder,IEnumerable<string> args){
        var ps=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,
            RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in args)ps.ArgumentList.Add(a);
        return ps;
    }
    private async Task<string> Image(string dir,params string[] args){
        var ps=StartInfo(Path.Combine(Engine,"qemu-img.exe"),dir,args);
        using var proc=Process.Start(ps)??throw new IOException("Couldn't start qemu-img.");
        var stdout=proc.StandardOutput.ReadToEndAsync();
        var stderr=proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync();
        var text=await stdout; var error=await stderr;
        if(proc.ExitCode!=0)throw new IOException($"Disk operation failed. {error} {text}".Trim());
        return text;
    }
    internal void ValidateMedia(Machine m){
        var path=Disk(m);
        CheckPath(path);
        CheckPath(Vars(m));
        // Every image this application creates is standalone qcow2 v3. Check the
        // header before invoking QEMU so no backing store can be followed.
        Span<byte> h=stackalloc byte[104];
        using var fs=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        fs.ReadExactly(h);
        if(BinaryPrimitives.ReadUInt32BigEndian(h)!=0x514649fb ||
           BinaryPrimitives.ReadUInt32BigEndian(h[4..])!=3 ||
           BinaryPrimitives.ReadUInt64BigEndian(h[8..])!=0 || BinaryPrimitives.ReadUInt32BigEndian(h[16..])!=0 ||
           BinaryPrimitives.ReadUInt32BigEndian(h[32..])!=0 ||
           (BinaryPrimitives.ReadUInt64BigEndian(h[72..]) & 4) !=0)
            throw new InvalidDataException("Expected a standalone SandVisor qcow2 disk.");
        if(BinaryPrimitives.ReadUInt64BigEndian(h[24..])!=((ulong)m.Settings.DiskGiB<<30))
            throw new InvalidDataException("Disk capacity differs from the machine configuration.");
        if(m.Settings.Firmware==Firmware.Uefi && new FileInfo(Vars(m)).Length!=540672)
            throw new InvalidDataException("Missing or invalid per-machine EFI settings.");
    }
    private void CreateVars(Machine m){
        if(m.Settings.Firmware==Firmware.Uefi && !File.Exists(Vars(m)))
            File.Copy(Path.Combine(Engine,"share","edk2-i386-vars.fd"),Vars(m));
    }
    public async Task<Machine> Create(string name,Settings settings,bool installLab=false){
        RequireName(name);
        if(installLab){
            if(settings.DiskGiB>1024)throw new InvalidDataException("Use a lab disk no larger than 1024 GiB.");
            if(!File.Exists(InstallMedia))throw new FileNotFoundException("Build the Linux lab media first.",InstallMedia);
            settings=settings with {Firmware=Firmware.Bios,Network=Network.Offline,Iso=null,BootIso=false};
        }
        settings.Check();
        var m=new Machine(Guid.NewGuid(),name.Trim(),Guid.NewGuid(),DateTimeOffset.UtcNow,settings,[],Lab:installLab);
        using var busy=Acquire(m.Id);
        var folder=Folder(m.Id);
        if(Directory.Exists(folder))throw new IOException("Duplicate VM ID.");
        Directory.CreateDirectory(folder);
        try{
            return await PrepareDisk(m,folder);
        }catch{
            var incomplete=Path.Combine(Root,".work","incomplete",m.Key);
            CheckPath(incomplete);
            Directory.CreateDirectory(Path.GetDirectoryName(incomplete)!);
            if(Directory.Exists(folder)&&!Directory.Exists(incomplete))Directory.Move(folder,incomplete);
            throw;
        }
    }
    private async Task<Machine> PrepareDisk(Machine m,string folder){
        var settings=m.Settings;
        File.WriteAllText(Path.Combine(folder,".owned"),m.Key);
        var slot=Slot(m.Id,m.Active);
        Directory.CreateDirectory(slot);
        if(m.Lab){
            // Convert only a private copy. The third MBR partition starts at
            // 64 MiB after the hybrid ISO. No host disk is opened.
            var raw=Path.Combine(slot,"first-boot.raw");
            using(var f=File.Open(raw,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                using var iso=File.OpenRead(InstallMedia);
                if(iso.Length>=64L<<20)throw new InvalidDataException("Unexpected lab image size.");
                await iso.CopyToAsync(f);
                f.Position=510;
                if(f.ReadByte()!=85 || f.ReadByte()!=170)throw new InvalidDataException("Invalid hybrid boot sector.");
                f.Position=512; f.Write(new byte[8]); // use DOS layout on this disk
                f.Position=478;
                using var writer=new BinaryWriter(f,System.Text.Encoding.UTF8,true);
                writer.Write(new byte[]{0,254,255,255,0x83,254,255,255});
                writer.Write((uint)131072);
                writer.Write(checked((uint)settings.DiskGiB*2097152-131072));
                f.Position=64L<<20;
                f.Write(System.Text.Encoding.ASCII.GetBytes("SVNEW01:"+m.Key));
                f.SetLength((64L<<20)+512);
            }
            await Image(slot,"convert","-f","raw","-O","qcow2",raw,"system.qcow2");
            File.Delete(raw);
            await Image(slot,"resize","-f","qcow2","system.qcow2",settings.DiskGiB+"G");
        } else {
            await Image(slot,"create","-f","qcow2","system.qcow2",settings.DiskGiB+"G");
        }
        CreateVars(m);
        ValidateMedia(m);Save(m);return m;
    }
    internal Machine Current(Machine vm){
        var m=Read(vm.Id);
        if(m.Revision!=vm.Revision || m.Active!=vm.Active)
            throw new IOException("This VM changed in a different session. Refresh the library.");
        return m;
    }
    private async Task<Machine> CloneSlot(Machine m, Settings settings){
        ValidateMedia(m);
        var next=m with{Active=Guid.NewGuid(),Settings=settings};
        var dir=Slot(m.Id,next.Active);
        Directory.CreateDirectory(dir);
        await Image(dir,"convert","-f","qcow2","-O","qcow2",Disk(m),"system.qcow2");
        if(settings.DiskGiB>m.Settings.DiskGiB)
            await Image(dir,"resize","-f","qcow2","system.qcow2",settings.DiskGiB+"G");
        if(File.Exists(Vars(m))) File.Copy(Vars(m),Vars(next));
        if(File.Exists(this.Preview(m))) File.Copy(this.Preview(m),this.Preview(next));
        CreateVars(next);
        await Image(dir,"check","-f","qcow2","system.qcow2");
        ValidateMedia(next);
        return next;
    }

    private Machine Commit(Machine m){
        var result=m with { Revision=checked(m.Revision+1) };
        Save(result);return result;
    }
    private static Checkpoint Keep(Machine m,string label) => new(m.Active,label,DateTimeOffset.UtcNow,m.Settings);
    public async Task<Machine> Edit(Machine vm,string name,Settings settings){
        using var lease=Acquire(vm.Id);
        var m=Current(vm);RequireName(name);settings.Check();
        if(m.Lab && (settings.Firmware!=Firmware.Bios||settings.Network!=Network.Offline))
            throw new InvalidDataException("The included lab uses BIOS and offline networking.");
        if(settings.DiskGiB<m.Settings.DiskGiB)throw new InvalidDataException("Shrinking a disk could lose files. Choose the current capacity or larger.");
        ValidateMedia(m);
        if(settings.DiskGiB>m.Settings.DiskGiB){
            var grown=await CloneSlot(m,settings);
            m=grown with { Snapshots=[..m.Snapshots,Keep(m,"Before expansion")] };
        }
        m=m with{Name=name.Trim(),Settings=settings};
        CreateVars(m);
        return Commit(m);
    }
    public async Task<Machine> Snapshot(Machine vm, string label){
        using var lease=Acquire(vm.Id);
        var m=Current(vm);
        RequireName(label);
        var fresh=await CloneSlot(m,m.Settings);
        return Commit(fresh with{ Snapshots=[..m.Snapshots,Keep(m,label.Trim())] });
    }
    public async Task<Machine> Restore(Machine vm,Guid checkpoint){
        using var lease=Acquire(vm.Id);
        var m=Current(vm);
        var snap=m.Snapshots.Single(s=>s.Slot==checkpoint);
        snap.Settings.Check();
        ValidateMedia(m);
        var restored=await CloneSlot(m with{Active=snap.Slot,Settings=snap.Settings},snap.Settings);
        return Commit(restored with {Snapshots=[..m.Snapshots,Keep(m,"Before restore")]});
    }
    public void Move(Machine vm,bool toTrash){
        using var lease=Acquire(vm.Id);
        var m=Read(vm.Id,!toTrash);
        if(m.Revision!=vm.Revision)throw new IOException("Refresh before moving this machine.");
        var from=Folder(vm.Id,!toTrash);
        var to=Folder(vm.Id,toTrash);
        if(Directory.Exists(to))throw new IOException("The destination already exists.");
        Directory.Move(from,to);
    }
    public Task<Session> Start(Machine vm,bool display=true) => Session.Launch(this,vm,display);
}
