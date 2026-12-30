using System.Diagnostics;
using System.Text.Json;
using System.Text;
using SandVisor;

internal static class Bench {
    static string ReadSerial(string path){
        try{
            using var f=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            using var r=new StreamReader(f);
            return r.ReadToEnd();
        } catch(IOException){return "";}
    }
    public static async Task Run(Library l,string[] a){
        if(a.Length is <5 or >6 || a[1] is not ("probe" or "bench" or "full" or "surfaces"))
            throw new ArgumentException("trial <bench|probe|full|surfaces> <video MiB> <seconds> <BIOS|UEFI> [Qxl|Standard|Virtio2D]");
        int video=int.Parse(a[2]),sec=int.Parse(a[3]);
        if(sec<1||sec>3600)throw new ArgumentException("Choose 1–3600 seconds.");
        var fw=Enum.Parse<Firmware>(a[4],true);
        var gpu=a.Length==6?Enum.Parse<Graphics>(a[5],true):Graphics.Qxl;
        string iso=a[1]=="surfaces"?l.IntegratedIso:l.LabIso;
        if(a[1]=="surfaces"&&gpu is not (Graphics.Qxl or Graphics.Virgl))throw new ArgumentException("This test needs a QXL display.");
        if(a[1]=="full" && Host.Memory().Ram<video+680)throw new InvalidOperationException("Insufficient available physical RAM for a full-range probe.");
        var s=new Settings(1,384,video,1,gpu,fw,Accelerator.Whpx,Network.Offline,iso,true);
        s.Check(true);
        var m=await l.Create("SandVisor test "+a[1],s);
        string mode=a[1] is "bench" or "surfaces"?a[1]:"probe";
        var folder=l.Folder(m.Id);
        var output=Path.Combine(l.Root,"evidence",DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+a[1]+"-"+video+"-"+m.Key[..6]);
        Directory.CreateDirectory(output);
        Console.WriteLine(output);
        byte[] bytes=new byte[512];
        Encoding.ASCII.GetBytes($"SandVisor offline scratch v1 62af8f17 {mode} {(a[1]=="full"?-1:sec)} {video}",bytes);
        // Only the 1 GiB scratch disk we just created gets a marker.
        var info=new ProcessStartInfo(Path.Combine(l.Engine,"qemu-io.exe")){
            WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true};
        File.WriteAllBytes(Path.Combine(folder,"bench-id.bin"),bytes);
        foreach(var arg in new[]{"-f","qcow2","-c","write -s bench-id.bin 64M 512",l.Disk(m)})info.ArgumentList.Add(arg);
        using(var io=Process.Start(info)!){await io.WaitForExitAsync();if(io.ExitCode!=0)throw new IOException("Cannot mark scratch media.");}
        var (ram,commit)=Host.Memory();
        List<Sample> samples=[];
        var session=await l.Start(m,false);
        double? ready=null;
        double next=0;
        bool captured=false;
        int rc;
        try{
            while(session.Running){
                var serial=ReadSerial(session.SerialFile);
                if(!ready.HasValue && serial.Contains("SV READY")){
                    ready=session.Elapsed;Console.WriteLine($"Ready at {ready:F3}s");
                }
                if(!captured&&serial.Contains("SV DRAW")){
                    await Task.Delay(260);
                    await session.Capture(Path.Combine(output,"frame.png"));captured=true;
                }
                if(session.Elapsed>next){
                    try{samples.Add(await session.Sample());}
                    catch(Exception ex)when(ex is IOException or InvalidOperationException && !session.Running){break;}
                    next=session.Elapsed+.5;
                    if(samples[^1].CommitFree<640 || (samples.Count>=5 && samples.TakeLast(5).All(x=>x.HostAvailable<240)))
                        throw new InvalidOperationException("Test stopped for host memory pressure.");
                }
                if(session.Elapsed>Math.Max(120+sec,video/8+120) || serial.Contains("SV interactive"))
                    throw new TimeoutException("Lab did not finish. Check the serial log.");
                await Task.Delay(50);
            }
            rc=await session.Exited;
        }finally{
            if(session.Running)await session.PowerOff();
            var text=ReadSerial(session.SerialFile);
            Console.WriteLine(text);
            File.WriteAllText(Path.Combine(output,"serial.log"),text);
            foreach(var f in Directory.GetFiles(Path.Combine(folder,"logs")).Where(p=>p.EndsWith(".args")||p.EndsWith(".engine.log")))
                File.Copy(f,Path.Combine(output,Path.GetFileName(f)),true);
            File.WriteAllText(Path.Combine(output,"run.json"),JsonSerializer.Serialize(new{
                Platform="SandVisor",MediaSHA256=Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(iso))),Engine=session.EngineVersion, m.Id,m.Settings,StartFreeMiB=ram,StartCommitMiB=commit,
                ReadySeconds=ready,TotalSeconds=session.Elapsed,Samples=samples },Library.Json));
            await session.DisposeAsync();
            l.Move(m,true);
        }
        if(mode=="surfaces"&&!ReadSerial(Path.Combine(output,"serial.log")).Contains("SV GEM objects="))throw new Exception("Missing GEM result.");
        if(rc!=0 || ready==null || !captured || !ReadSerial(Path.Combine(output,"serial.log")).Contains("SV COMPLETE rc=0"))
            throw new Exception("Incomplete test. Inspect "+output);
    }
}
