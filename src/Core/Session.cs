using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace SandVisor;

public record Sample(double Seconds, double CpuPercent, long Resident, long Private, long DiskRead, long DiskWrite,
    long HostAvailable, long CommitFree, int Threads, string State);

/// <summary>One owned child process, with a private QMP channel and a single local display connection.</summary>
public sealed class Session : IAsyncDisposable
{
    private readonly Process proc;
    private Microsoft.Win32.SafeHandles.SafeFileHandle? job;
    private readonly FileStream lease;
    private readonly Stopwatch wall=new();
    private readonly ConcurrentDictionary<int,TaskCompletionSource<JsonElement>> pending=new();
    private readonly TaskCompletionSource greeting=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim writing=new(1);
    private readonly SemaphoreSlim sampling=new(1);
    private readonly StringBuilder errors=new();
    private readonly string folder;
    private readonly string logFile;
    private int sequence;
    private Task<int> finished=null!;
    private double lastWall, lastCpu;
    public Machine Machine {get;}
    public string SerialFile {get;}
    public string LogFile=>logFile;
    public int Pid=>proc.Id;
    public double Elapsed=>wall.Elapsed.TotalSeconds;
    public bool Running=>!proc.HasExited;
    public Task<int> Exited=>finished;
    public RemoteDisplay? Display {get;private set;}
    public string EngineVersion {get;private set;}="";
    public string Diagnostics {get{lock(errors)return errors.ToString();}}
    private Session(Machine machine, Process process, FileStream handle,string dir,string serial,string log){
        Machine=machine;proc=process;lease=handle;folder=dir;SerialFile=serial;logFile=log;
    }
    private static string FileArg(string path) => path.Replace(",",",,");
    internal static IEnumerable<string> Args(Library lib,Machine m,string serial,int? port){
        var s=m.Settings;
        string card=s.Graphics switch {
            Graphics.Standard=>$"VGA,vgamem_mb={s.Video}",
            Graphics.Virtio2D=>$"virtio-vga,max_hostmem={s.Video}M",
            _=>$"qxl-vga,ram_size_mb=64,vgamem_mb=16,vram_size_mb=32,vram64_size_mb={s.Video}"
        };
        List<string> a=["-L",Path.Combine(lib.Engine,"share"),"-name","SandVisor-"+m.Key,
            "-uuid",m.Id.ToString(),"-accel",s.Accelerator==Accelerator.Whpx?"whpx":"tcg",
            "-machine","q35","-nodefaults","-cpu",s.Accelerator==Accelerator.Whpx?"qemu64,svm=off":"max",
            "-m",s.Memory.ToString(),"-smp",$"cpus={s.Cpu},sockets=1,cores={s.Cpu},threads=1",
            "-device",card,"-boot",s.BootIso?"order=dc,menu=on":"order=cd,menu=on",
            "-drive",$"file={FileArg(lib.Disk(m))},if=none,format=qcow2,id=system",
            "-device","ide-hd,drive=system,bus=ide.0","-serial","file:"+FileArg(serial),
            "-qmp","stdio"];

        // QXL owns the primary display. The guest can select the separate
        // VirtIO node for accelerated OpenGL work without relying on its scanout.
        if(s.Graphics==Graphics.Virgl)a.AddRange(["-device","virtio-gpu-gl-pci"]);
        if(s.Iso!=null)a.AddRange(["-drive",$"file={FileArg(s.Iso)},if=none,id=cdrom,media=cdrom,format=raw,readonly=on",
                                   "-device","ide-cd,drive=cdrom,bus=ide.1"]);
        if(s.Firmware==Firmware.Uefi)a.AddRange([
            "-drive",$"if=pflash,unit=0,format=raw,file={FileArg(Path.Combine(lib.Engine,"share","edk2-x86_64-code.fd"))},readonly=on",
            "-drive",$"if=pflash,unit=1,format=raw,file={FileArg(lib.Vars(m))}"]);
        if(m.Lab && !s.BootIso)a.AddRange(["-fw_cfg","name=opt/sandvisor/lab,string="+m.Key]);
        a.AddRange(["-nic",s.Network==Network.Nat?"user,model=e1000e":"none"]);
        string output=s.Graphics==Graphics.Virgl?"egl-headless":"none";
        if(port!=null){
            // QEMU initiates a single reverse connection. No listening QEMU port.
            a.AddRange(["-display",output,"-vnc",$"127.0.0.1:{port},reverse=on",
                        "-device","qemu-xhci,id=usb","-device","usb-tablet,bus=usb.0"]);
        } else a.AddRange(["-display",output]);
        return a;
    }
    internal static async Task<Session> Launch(Library lib,Machine m,bool display){
        var lease=lib.Acquire(m.Id);
        TcpListener? listener=null;
        Process? child=null;
        Session? session=null;
        var started=false;
        try{
            m=lib.Current(m);m.Settings.Check(true);lib.ValidateMedia(m);
            var dir=lib.Folder(m.Id);
            var logs=Path.Combine(dir,"logs");lib.CheckPath(logs);Directory.CreateDirectory(logs);
            var prefix=Path.Combine(logs,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")[..6]);
            if(display){
                listener=new TcpListener(IPAddress.Loopback,0){ExclusiveAddressUse=true};
                listener.Start(1);
            }
            int? port=(listener?.LocalEndpoint as IPEndPoint)?.Port;
            var args=Args(lib,m,prefix+".serial.log",port).ToArray();
            var ps=Library.StartInfo(lib.Qemu,dir,args);
            ps.RedirectStandardInput=true;
            ps.StandardInputEncoding=new UTF8Encoding(false);
            ps.StandardOutputEncoding=Encoding.UTF8;
            child=new Process{StartInfo=ps};
            session=new(m,child,lease,dir,prefix+".serial.log",prefix+".engine.log");
            File.WriteAllLines(prefix+".args",args);
            session.wall.Start();
            if(!child.Start())throw new IOException("Failed to launch the QEMU runtime.");
            started=true;
            session.job=ProcessLifetime.Track(child);
            var monitor=session.ReadQmp();
            var diag=session.ReadErrors();
            session.finished=session.Reap(monitor,diag);
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
            // Connect the viewer before waiting for QMP. Some builds initialize
            // their display before they start dispatching monitor commands.
            Task<RemoteDisplay>? connect=listener==null?null:RemoteDisplay.Accept(listener,child.Id,timeout.Token);
            if(connect!=null){
                if(await Task.WhenAny(connect,session.finished)==session.finished)
                    throw new IOException("Engine exited during display setup. "+session.Diagnostics);
                session.Display=await connect;
            }
            await session.greeting.Task.WaitAsync(timeout.Token);
            await session.Command("qmp_capabilities");
            return session;
        }catch(Exception ex){
            if(started && child!=null && !child.HasExited){
                try{child.Kill();await child.WaitForExitAsync();}catch(InvalidOperationException){}
            }
            if(session?.Display!=null)session.Display.Dispose();
            var info=session?.Diagnostics;
            session?.job?.Dispose();
            child?.Dispose();
            lease.Dispose();
            throw new IOException(ex.Message+(string.IsNullOrWhiteSpace(info)?"":"\n"+info),ex);
        }finally{listener?.Stop();}
    }
    private async Task ReadErrors(){
        try{
            using var output=new StreamWriter(logFile,false,Encoding.UTF8){AutoFlush=true};
            while(await proc.StandardError.ReadLineAsync() is { } line){
                lock(errors){
                    if(errors.Length>8192)errors.Remove(0,4096);
                    errors.AppendLine(line);
                }
                if(output.BaseStream.Position<4_194_304)await output.WriteLineAsync(line);
            }
        }catch(IOException ex){lock(errors)errors.AppendLine(ex.Message);}
    }
    private async Task<int> Reap(Task monitor,Task diag){
        try{
            await proc.WaitForExitAsync();
            wall.Stop();
            await Task.WhenAll(monitor,diag);
            return proc.ExitCode;
        }finally{Display?.Dispose();job?.Dispose();lease.Dispose();}
    }
    private async Task ReadQmp(){
        try{
            while(await proc.StandardOutput.ReadLineAsync() is { } line){
                if(!line.StartsWith('{'))continue;
                using var doc=JsonDocument.Parse(line);
                var obj=doc.RootElement;
                if(obj.TryGetProperty("QMP",out var hello)){
                    var v=hello.GetProperty("version").GetProperty("qemu");
                    EngineVersion=$"{v.GetProperty("major")}.{v.GetProperty("minor")}.{v.GetProperty("micro")}";
                    greeting.TrySetResult();continue;
                }
                if(!obj.TryGetProperty("id",out var id) || !pending.TryRemove(id.GetInt32(),out var waiter))continue;
                if(obj.TryGetProperty("error",out var error))
                    waiter.TrySetException(new IOException(error.GetProperty("desc").GetString()));
                else waiter.TrySetResult(obj.GetProperty("return").Clone());
            }
        }catch(Exception ex){lock(errors)errors.AppendLine(ex.Message);}
        finally{
            var eof=new EndOfStreamException("The VM monitor closed.");
            greeting.TrySetException(eof);
            foreach(var pair in pending)pair.Value.TrySetException(eof);
        }
    }
    private async Task<JsonElement> Command(string name,object? args=null){
        var id=Interlocked.Increment(ref sequence);
        var tcs=new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id]=tcs;
        try{
            var text=JsonSerializer.Serialize(new {execute=name,arguments=args??new{},id});
            await writing.WaitAsync();
            try{
                await proc.StandardInput.WriteLineAsync(text);
                await proc.StandardInput.FlushAsync();
            }finally{writing.Release();}
            return await tcs.Task.WaitAsync(TimeSpan.FromSeconds(12));
        }finally{pending.TryRemove(id,out _);}
    }

    public Task Pause()=>Command("stop");
    public Task Resume()=>Command("cont");
    public Task Restart()=>Command("system_reset");
    public Task Shutdown()=>Command("system_powerdown");
    public async Task PowerOff(){
        if(!Running)return;
        try{await Command("quit");}catch(EndOfStreamException){}
        await finished.WaitAsync(TimeSpan.FromSeconds(15));
    }
    public Task Capture(string destination) => Command("screendump",new {filename=Path.GetFullPath(destination),format="png"});
    public Task SendKey(params string[] keys) => Command("send-key",new {keys=keys.Select(k=>new {type="qcode",data=k}).ToArray()});
    public async Task<Sample> Sample(){
        await sampling.WaitAsync();
        try{
            var status=(await Command("query-status")).GetProperty("status").GetString()??"unknown";
            var blocks=await Command("query-blockstats");
            long reads=0,writes=0;
            foreach(var item in blocks.EnumerateArray()){
                if(!item.TryGetProperty("device",out var id) || id.GetString()!="system")continue;
                var stats=item.GetProperty("stats");
                reads+=stats.GetProperty("rd_bytes").GetInt64();
                writes+=stats.GetProperty("wr_bytes").GetInt64();
            }
            proc.Refresh();
            double now=Elapsed, seconds=proc.TotalProcessorTime.TotalSeconds;
            double cpu=(seconds-lastCpu)*100/Math.Max(now-lastWall,0.001)/Environment.ProcessorCount;
            lastCpu=seconds;lastWall=now;
            var (ram,commit)=Host.Memory();
            return new Sample(now,Math.Clamp(cpu,0,100),proc.WorkingSet64,proc.PrivateMemorySize64,reads,writes,ram,commit,proc.Threads.Count,status);
        }finally{sampling.Release();}
    }
    public async ValueTask DisposeAsync(){
        if(Running)throw new InvalidOperationException("Shut down the guest before disposing the session.");
        await finished;
        proc.Dispose();writing.Dispose();sampling.Dispose();
    }
}
