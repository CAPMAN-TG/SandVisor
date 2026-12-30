using System.Diagnostics;
using System.Text;
using System.Text.Json;
using SandVisor;

static partial class Program
{
    static async Task<int> Main(string[] args){
        try{
            var cmd=args.FirstOrDefault()??"help";
            var l=new Library(testing:cmd is "check" or "trial" or "view-test" or "gpu-test" or "installer-test");
            switch(cmd){
                case "list": Console.WriteLine(JsonSerializer.Serialize(l.List(),Library.Json));break;
                case "lab":
                    var labGpu=args.Length>2?Enum.Parse<Graphics>(args[2],true):Graphics.Virtio2D;
                    var vm=await l.Create(args.Length>1?args[1]:"Alpine Linux",new Settings(1,384,128,4,labGpu),true);
                    Console.WriteLine(vm.Key);break;
                case "configure-desktop":await ConfigureDesktop(l,Guid.Parse(args[1]));break;
                case "verify-desktop":await VerifyDesktop(l,Guid.Parse(args[1]));break;
                case "capture-desktop":await CaptureDesktop(l,Guid.Parse(args[1]));break;
                case "login-desktop":await LoginDesktop(l,Guid.Parse(args[1]));break;
                case "prepare-desktop":
                    var installer=Path.Combine(l.Root,"media","alpine-extended-3.25.1-x86_64.iso");
                    if(!File.Exists(installer))throw new FileNotFoundException("Alpine Extended installer is missing.",installer);
                    var desktop=await l.Create("Alpine Desktop Setup",new Settings(2,2048,128,24,Graphics.Virtio2D,Firmware.Bios,Accelerator.Whpx,Network.Nat,installer,true));
                    Console.WriteLine(desktop.Key);break;
                case "installer-test":await StockInstall(l,args.Length>1?Enum.Parse<Firmware>(args[1],true):Firmware.Bios);break;
                case "check":await Exercise(l);break;
                case "view-test":case "gpu-test":await TestView(l,cmd=="gpu-test",Enum.Parse<Graphics>(args[1],true));break;
                case "trial":await Trial(l,args);break;
                case "power-test":await PowerTest(l,Guid.Parse(args[1]));break;
                case "snapshot":
                    if(args.Length!=3)throw new ArgumentException("sv snapshot <VM-UUID> <label>");
                    var saved=await l.Snapshot(l.Read(Guid.Parse(args[1])),args[2]);
                    Console.WriteLine(saved.Snapshots.Last().Slot);break;
                case "recover":l.Move(l.Read(Guid.Parse(args[1]),true),false);break;
                default:
                    Console.WriteLine("SandVisor | sv list | sv lab [name] | sv recover <VM-UUID> | sv check");
                    Console.WriteLine("sv power-test <lab-UUID> | sv snapshot <VM-UUID> <label> | sv view-test <adapter> | sv gpu-test Virgl | sv installer-test <Bios|Uefi>");
                    Console.WriteLine("sv trial <bench|probe|full|surfaces> <MiB> <seconds> <BIOS|UEFI> [Qxl|Standard|Virtio2D|Virgl]");
                    break;
            }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    private static async Task Until(Func<bool> predicate,int seconds,string reason){
        var due=Stopwatch.StartNew();
        while(!predicate()){
            if(due.Elapsed.TotalSeconds>seconds)throw new TimeoutException(reason);
            await Task.Delay(100);
        }
    }
    private static string Serial(Session s){
        try{
            using var fs=File.Open(s.SerialFile,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(fs.Length>1024*1024)fs.Position=fs.Length-1024*1024;
            using var reader=new StreamReader(fs);
            return reader.ReadToEnd();
        }catch(IOException){return "";}
    }
    static void Require(bool ok,string why){if(!ok)throw new InvalidOperationException(why);}
    static async Task Type(RemoteDisplay r,string text){
        foreach(char ch in text){
            uint key=ch=='\n'?0xff0du:ch;
            bool shift=char.IsUpper(ch)||"~!@#$%^&*()_+{}|:\"<>?".Contains(ch);
            if(shift)r.Key(0xffe1,true);
            r.Key(key,true);
            await Task.Delay(16);
            r.Key(key,false);
            if(shift)r.Key(0xffe1,false);
            await Task.Delay(16);
        }
    }
    static async Task Finish(Session s){
        if(s.Running){
            await s.Shutdown();
            try{await s.Exited.WaitAsync(TimeSpan.FromSeconds(15));}
            catch(TimeoutException){await s.PowerOff();}
        }
        await s.DisposeAsync();
    }
    static async Task PowerTest(Library l,Guid id){
        var m=l.Read(id);
        Require(m.Lab && m.Settings.Network==Network.Offline && m.Settings.Iso==null,"Only the dedicated offline lab can be initialized.");
        var s=await l.Start(m);
        var samples=new List<Sample>();
        try{
            while(s.Running && !Serial(s).Contains("SV ROOT label") && s.Elapsed<90){
                samples.Add(await s.Sample());
                await Task.Delay(500);
            }
            Require(Serial(s).Contains("SV ROOT label"),"No installed Linux root.");
            for(int i=0;i<10;i++){
                await Task.Delay(500);
                samples.Add(await s.Sample());
            }
            Console.WriteLine(Serial(s));
            await l.SavePreview(s);
            await s.Shutdown();
            await s.Exited.WaitAsync(TimeSpan.FromSeconds(30));
            Require(Serial(s).Contains("SV SYNC"),"Clean shutdown unavailable.");
            l.SaveHistory(s,samples);
        }finally{await Finish(s);}
    }
    static async Task TestView(Library l,bool renderer,Graphics adapter){
        var iso=renderer?Path.Combine(l.Root,"media","SandVisor-Graphics.iso"):null;
        var m=await l.Create("SandVisor screen test",new Settings(1,renderer?512:384,128,1,adapter,Iso:iso,BootIso:renderer),!renderer);
        string dir=Path.Combine(l.Root,"evidence","screen-"+adapter+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);Console.WriteLine(dir);
        using var check=new StreamWriter(Path.Combine(dir,"check.txt")){AutoFlush=true};
        void Record(string txt){Console.WriteLine(txt);check.WriteLine(txt);}
        Session? s=null;
        try{
            s=await l.Start(m);
            var view=s.Display!;
            await Until(()=>!s.Running||Serial(s).Contains(renderer?"SV READY":"SV ROOT label"),75,"Linux failed to boot.");
            Require(s.Running,"The engine exited before the guest became ready.");
            await Task.Delay(renderer?200:900);
            Record($"Initial screen {view.Width}x{view.Height} version={view.Version} ext={view.CanResize}");
            if(renderer){
                await Until(()=>!s.Running||Serial(s).Contains("SV PRESENT"),90,"GPU readback timeout.");
                if(s.Running){
                    await Task.Delay(800);
                    await s.Capture(Path.Combine(dir,"present.png"));
                    Record($"GPU display {view.Width}x{view.Height} frame={view.Version}");
                }
                int rc=await s.Exited.WaitAsync(TimeSpan.FromSeconds(100));
                var text=Serial(s);
                Record(text);
                Require(File.Exists(Path.Combine(dir,"present.png")) && text.Contains("SV PRESENT"),"No GPU copy on QXL.");
                Require(rc==0&&text.Contains("SV GL status=0")&&text.Contains("triangle_pixels=4032 errors=0"),"GL renderer check failed.");
            }else{
                await s.Capture(Path.Combine(dir,"initial.png"));
                var initial=view.Version;
                Require(view.Width>=800 && view.Height>=600,"No active Linux screen.");
                var before=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(dir,"initial.png")));
                await Type(view,"echo lab-display > /dev/ttyS0\n");
                await Until(()=>Serial(s).Contains("lab-display"),10,"Keyboard echo failed.");
                await Task.Delay(500);
                Record($"After typing version={view.Version} error={view.Error}");
                Require(view.Version>initial && view.Error==null,"The guest did not repaint.");
                await s.Capture(Path.Combine(dir,"typed.png"));
                var after=System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(dir,"typed.png")));
                Require(!before.SequenceEqual(after),"Guest image did not change after typing.");
                if(view.CanResize){
                    foreach(var dimensions in new[]{(800,600),(1280,720)}){
                        view.Resize(dimensions.Item1,dimensions.Item2);
                        await Task.Delay(2150);
                        Record($"Requested {dimensions.Item1}x{dimensions.Item2} actual {view.Width}x{view.Height}");
                        if(adapter==Graphics.Virtio2D)Require(view.Width==dimensions.Item1&&view.Height==dimensions.Item2,"Guest resize failed.");
                    }
                }
                await s.Capture(Path.Combine(dir,"final.png"));
                await s.Shutdown();
                Require(await s.Exited.WaitAsync(TimeSpan.FromSeconds(30))==0 && Serial(s).Contains("SV SYNC"),"Shutdown failed.");
            }
            Record("PASS");
        }finally{
            try{
                if(s!=null){
                    await Finish(s);
                    File.Copy(s.SerialFile,Path.Combine(dir,"serial.log"),true);
                }
            }finally{
                var logs=Path.Combine(l.Folder(m.Id),"logs");
                if(Directory.Exists(logs))foreach(var source in Directory.GetFiles(logs))
                    File.Copy(source,Path.Combine(dir,Path.GetFileName(source)),true);
                if(!l.IsLocked(m.Id))l.Move(m,true);
            }
        }
    }
    static async Task Exercise(Library l){
        var dir=Path.Combine(l.Root,"evidence","lifecycle-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        using var log=new StreamWriter(Path.Combine(dir,"check.txt")){AutoFlush=true};
        void Record(string text){Console.WriteLine(text);log.WriteLine(text);}
        var m=await l.Create("SandVisor lifecycle check",new Settings(1,384,128,1),true);
        Record("Created "+m.Key+"    "+dir);
        async Task Run(int n,string input,string wanted,bool useShell){
            var s=await l.Start(m);
            try{
                Record($"QEMU {s.EngineVersion} PID {s.Pid} {s.SerialFile}");
                Require(l.IsLocked(m.Id),"Exclusive lease missing");
                await Until(()=>Serial(s).Contains("SV ROOT label"),75,"Did not reach the installed root.");
                await Task.Delay(800);
                var r=s.Display!;
                Record($"RFB {r.Width}x{r.Height} frame {r.Version} resize protocol {r.CanResize}");
                Require(r.Version>1 && r.Width>0 && r.Height>0&&r.Error==null,"Framebuffer missing. "+r.Error);
                if(n==1){
                    await s.Pause();Require((await s.Sample()).State=="paused","Pause did not take.");
                    await s.Resume();Require((await s.Sample()).State=="running","Resume did not take.");
                    Record("Paused and resumed");
                    if(r.CanResize){r.Resize(800,600);await Task.Delay(1300);Record($"Mode after 800x600 hint {r.Width}x{r.Height}");}
                }
                Require(Serial(s).Contains("SV INSTALL complete")==(n==1),"Unexpected install status");
                long start=r.Version;
                await Type(r,input+"\n");
                await Until(()=>Serial(s).Contains(wanted),12,"Guest input/readback failed. "+r.Error);
                await Task.Delay(400);
                Require(r.Version>start,"No repaint after keyboard input.");
                Record($"Boot {n} guest confirmed {wanted} with {r.Version} updates");
                await s.Capture(Path.Combine(dir,$"boot{n}.png"));
                Record(JsonSerializer.Serialize(await s.Sample()));
                if(useShell)await Type(r,"exit\n");else await s.Shutdown();
                Require(await s.Exited.WaitAsync(TimeSpan.FromSeconds(25))==0 && Serial(s).Contains("SV SYNC"),"Unclean guest shutdown");
            }finally{
                if(s.Running)try{await s.Capture(Path.Combine(dir,$"pending{n}.png"));}catch(IOException){}
                await Finish(s);
                File.Copy(s.SerialFile,Path.Combine(dir,$"boot{n}.log"),true);
            }
        }
        await Run(1,"echo amber > proof; cat proof > /dev/ttyS0","amber",true);
        m=await l.Snapshot(m,"Original disk");
        Record("Saved original disk");
        m=await l.Edit(m,m.Name,m.Settings with{Video=256,DiskGiB=2});
        await Run(2,"echo blue > proof; cat proof > /dev/ttyS0","blue",false);
        m=await l.Restore(m,m.Snapshots[0].Slot);
        Require(m.Settings.Video==128 && m.Settings.DiskGiB==1,"Settings did not roll back.");
        await Run(3,"cat proof > /dev/ttyS0","amber",true);
        l.Move(m,true);Require(!Directory.Exists(l.Folder(m.Id)),"VM still active after deletion.");
        l.Move(m,false);Require(l.Read(m.Id).Id==m.Id,"Recovery failed");
        Record("Restored disk contents, settings, reversible removal and recovery verified.");
        l.Move(m,true);
    }
    private static Task Trial(Library l,string[] args)=>Bench.Run(l,args);
}
