using SandVisor;
using System.Diagnostics;
using System.Security.Cryptography;

static partial class Program {
    // This test can only install into the disk made within this call. It never
    // accepts a path, an existing VM ID, or an arbitrary command from the CLI.
    static async Task StockInstall(Library l,Firmware firmware){
        var source=Path.Combine(l.Root,"media","alpine-extended-3.25.1-x86_64.iso");
        const string digest="13aafcc944ad8d6a57c1ebc1b1c732f898cf7a32a093109e06c58b665d110a08";
        using(var iso=File.OpenRead(source)){
            Require(Convert.ToHexStringLower(SHA256.HashData(iso))==digest,"Unexpected distribution media.");
        }
        var dir=Path.Combine(l.Root,"evidence","installer-"+firmware+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        Console.WriteLine(dir);
        using var stream=new StreamWriter(Path.Combine(dir,"results.txt")){AutoFlush=true};
        void Record(string line){Console.WriteLine(line);stream.WriteLine(line);}
        var cfg=new Settings(2,1280,128,4,Graphics.Virtio2D,firmware,Accelerator.Whpx,Network.Offline,source,true);
        cfg.Check(true);
        var m=await l.Create("Stock Alpine installer trial",cfg);
        Record($"Alpine Extended official x86_64 ISO SHA-256 {digest}");
        Record($"Created new private 4 GiB qcow2 for {m.Key} with {firmware}, 2 vCPUs, 1280 MiB RAM and no NIC");
        async Task Boot(bool disk){
            var name=disk?"disk":"optical";
            var s=await l.Start(m);
            var r=s.Display!;
            async Task Shot(string label){
                if(s.Running)await s.Capture(Path.Combine(dir,name+"-"+label+".png"));
            }
            async Task Send(string command){
                await Type(r,command+"\n");await Task.Delay(450);
            }
            try{
                var state=await s.Sample();
                Record($"{name} boot {state.State} PID {s.Pid}");
                // Alpine's distribution ISO uses the local VT. Allow real
                // firmware, kernel and OpenRC startup before any key events.
                // When offered, use the guest serial login marker to avoid a timing dependency.
                var waiting=Stopwatch.StartNew();
                while(s.Running && !Serial(s).Contains(" login:") &&
                    waiting.Elapsed.TotalSeconds<(disk?45:75))await Task.Delay(300);
                await Task.Delay(1850);
                await Shot("login");
                Require(s.Running && r.Error==null,"Installer exited or console unavailable.");
                await Send("root");await Task.Delay(850);
                await Send("echo stocklogin > /dev/ttyS0");
                await Task.Delay(500);
                await Shot("shell");
                await Until(()=>Serial(s).Contains("stocklogin"),8,"The local guest shell was not ready. See the captured console.");
                if(disk){
                    await Send("cat /etc/alpine-release > /dev/ttyS0");
                    await Send("cat /proc/mounts > /dev/ttyS0");
                    await Send("cat /etc/hostname > /dev/ttyS0");
                    await Send("uname -a");
                    await Send("df -h /");
                    await Send("cat /etc/hostname");
                    await Shot("installed");
                    var serial=Serial(s);
                    Require(serial.Contains("3.25.1") && serial.Contains("sandvisorqa") &&
                        serial.Split('\n').Any(line=>line.StartsWith("/dev/")&&line.Contains(" / ext4 ")),
                        "Did not confirm the installed operating system on ext4.");
                    Record("PASS  Booted without optical media and read the installed root filesystem.");
                }else{
                    // Verify the device identity, capacity and empty partition table
                    // in the new guest before invoking the stock distribution installer.
                    await Send("cat /sys/block/sda/size > /dev/ttyS0");
                    await Send("cat /sys/block/sda/device/model > /dev/ttyS0");
                    await Send("test -b /dev/sda1 || echo emptydisk > /dev/ttyS0");
                    await Send("cat /etc/alpine-release > /dev/ttyS0");
                    var serial=Serial(s);
                    Require(m.Revision==1 && m.Snapshots.Length==0 && m.Settings==cfg && !m.Lab &&
                        serial.Contains("8388608") && serial.Contains("QEMU HARDDISK") &&
                        serial.Contains("emptydisk") && serial.Contains("3.25.1"),"New empty private disk or ISO check failed.");
                    Record("Confirmed distribution version and blank virtual disk from the guest.");
                    await Send("echo sandvisorqa > /etc/hostname");
                    await Send("cat /etc/apk/repositories > /dev/ttyS0");
                    await Send("ERASE_DISKS=/dev/sda setup-disk -m sys -s 0 -k lts /dev/sda > /dev/ttyS0 2>&1 && echo diskcomplete > /dev/ttyS0 || echo diskfailed > /dev/ttyS0");
                    await Task.Delay(1500);
                    await Shot("installing");
                    await Until(()=>!s.Running || Serial(s).Contains("diskcomplete") || Serial(s).Contains("diskfailed"),360,"The installer did not finish. See optical serial output.");
                    Require(Serial(s).Contains("diskcomplete"),"The standard installer failed.");
                    await Send("fdisk -l /dev/sda");
                    await Shot("partitions");
                    Record($"PASS  Standard setup-disk completed, virtual disk file now {l.DiskBytes(m):N0} bytes.");
                }
                await Send("sync");
                await Send("poweroff");
                Require(await s.Exited.WaitAsync(TimeSpan.FromSeconds(55))==0,"Guest poweroff failed.");
            }finally{
                if(s.Running)try{await Shot("pending");}catch(IOException){}
                await Finish(s);
                File.Copy(s.SerialFile,Path.Combine(dir,name+".serial.log"),true);
                File.Copy(s.LogFile,Path.Combine(dir,name+".engine.log"),true);
                File.Copy(s.LogFile.Replace(".engine.log",".args"),Path.Combine(dir,name+".args"),true);
            }
        }
        try{
            await Boot(false);
            m=await l.Edit(m,m.Name,m.Settings with {Iso=null,BootIso=false});
            Require(m.Settings.Iso==null&&m.Settings.BootIso==false,"Optical media still attached.");
            await Boot(true);
            Record("COMPLETE");
        }finally{
            if(!l.IsLocked(m.Id))l.Move(m,true);
        }
    }
}
