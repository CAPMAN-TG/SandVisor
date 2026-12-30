using SandVisor;

static partial class Program
{
    static string ShellQuote(string value) => "'" + value.Replace("'", "'\\''") + "'";

    static string OwnerPassword()
    {
        var password = Environment.GetEnvironmentVariable("SV_OWNER_PASSWORD");
        if (string.IsNullOrEmpty(password)) throw new InvalidOperationException("Set SV_OWNER_PASSWORD before running a desktop provisioning or login check.");
        return password;
    }

    static async Task LoginDesktop(Library l,Guid id)
    {
        var password=OwnerPassword();
        var m=l.Read(id);
        var s=await l.Start(m);
        try
        {
            await Until(()=>Serial(s).Contains("Kernel ")||!s.Running,75,"Alpine did not boot.");
            await Task.Delay(7000);
            await Type(s.Display!,password+"\n");
            await Task.Delay(15000);
            var dir=Path.Combine(l.Root,"evidence","desktop-setup-verified");
            Directory.CreateDirectory(dir);
            var img=Path.Combine(dir,"owner-desktop.png");
            await s.Capture(img);
            Console.WriteLine(img);
            await s.PowerOff();
        }
        finally { Environment.SetEnvironmentVariable("SV_OWNER_PASSWORD",null); if(s.Running)await s.PowerOff(); await Finish(s); }
    }
    static async Task CaptureDesktop(Library l,Guid id)
    {
        var m=l.Read(id);
        var s=await l.Start(m);
        try
        {
            await Until(()=>Serial(s).Contains("Kernel ")||!s.Running,75,"Alpine did not boot.");
            await Task.Delay(10000);
            var dir=Path.Combine(l.Root,"evidence","desktop-setup-verified");
            Directory.CreateDirectory(dir);
            var img=Path.Combine(dir,"login.png");
            await s.Capture(img);
            Console.WriteLine(img);
            await s.PowerOff();
        }
        finally { if(s.Running)await s.PowerOff(); await Finish(s); }
    }
    static async Task VerifyDesktop(Library l, Guid id)
    {
        var password=OwnerPassword();
        var m=l.Read(id);
        Require(m.Name=="Alpine Desktop Setup" && m.Settings.Iso==null,"Unexpected desktop VM state.");
        var s=await l.Start(m);
        try
        {
            await Until(()=>Serial(s).Contains(" login:")||!s.Running,90,"No installed login prompt.");
            Require(s.Running,"Guest stopped.");
            await Type(s.Display!,"root\n");
            await Task.Delay(800);
            var command=$"""id Owner; test -x /usr/bin/startxfce4 && echo XFCE_EXEC_OK; rc-update show 2>/dev/null | grep -E 'lightdm|dbus' || true; result=$(printf '%s\n' {ShellQuote(password)} | su Owner -c 'sudo -S -p "" whoami' 2>&1); echo "$result" > /dev/ttyS0; echo SV_VERIFY_END > /dev/ttyS0""";
            await Type(s.Display!,command+"\n");
            await Until(()=>Serial(s).Contains("SV_VERIFY_END")||!s.Running,40,"Account verification failed.");
            var log=Serial(s);
            Require(log.Contains("uid=")&&log.Contains("XFCE_EXEC_OK")&&
                log.Contains("wheel")&&log.Contains("root"),"Owner/XFCE/sudo verification failed.");
            Console.WriteLine("Owner is in wheel, XFCE launcher exists, and sudo returned root.");
            var dir=Path.Combine(l.Root,"evidence","desktop-setup-verified");
            Directory.CreateDirectory(dir);
            await Task.Delay(1000);
            if(s.Running)await s.Capture(Path.Combine(dir,"guest.png"));
            await s.PowerOff();
        }
        finally { Environment.SetEnvironmentVariable("SV_OWNER_PASSWORD",null); if(s.Running)await s.PowerOff(); await Finish(s); }
    }
    static async Task ConfigureDesktop(Library l, Guid id)
    {
        var secret = OwnerPassword();
        var m = l.Read(id);
        Require(m.Name == "Alpine Desktop Setup" && !m.Lab && m.Settings.Network == Network.Nat,
            "Unexpected VM.");
        Require(m.Snapshots.Any(x => x.Label == "Before Owner and XFCE setup"),
            "The dedicated installer checkpoint is missing.");
        m = await l.Edit(m, m.Name, m.Settings with { Iso = null, BootIso = false });
        var s = await l.Start(m);
        try
        {
            await Until(() => Serial(s).Contains(" login:") || !s.Running, 90, "No login prompt.");
            Require(s.Running, "Guest stopped.");
            await Type(s.Display!, "root\n");
            await Task.Delay(800);
            async Task Step(string cmd, string marker, int seconds = 120)
            {
                await Type(s.Display!, cmd + $" && echo {marker} > /dev/ttyS0\n");
                await Until(() => Serial(s).Contains(marker) || !s.Running, seconds, marker + " timed out.");
                Require(s.Running && Serial(s).Contains(marker), marker + " failed.");
                Console.WriteLine(marker);
            }
            await Step("id | grep -q 'uid=0'", "SV_ROOT_OK", 15);
            await Step("ip link set eth0 up && udhcpc -i eth0 -q -t 5 -T 3", "SV_NETWORK_OK", 45);
            await Step("printf '%s\\n' 'https://dl-cdn.alpinelinux.org/alpine/v3.25/main' 'https://dl-cdn.alpinelinux.org/alpine/v3.25/community' > /etc/apk/repositories && apk update", "SV_APK_UPDATED", 120);
            await Step("apk add sudo", "SV_SUDO_INSTALLED", 180);
            await Step($"id Owner >/dev/null 2>&1 || adduser -D Owner; adduser Owner wheel >/dev/null 2>&1 || true; printf '%s\\n' {ShellQuote("Owner:" + secret)} | chpasswd; mkdir -p /etc/sudoers.d; printf '%s\\n' '%wheel ALL=(ALL:ALL) ALL' > /etc/sudoers.d/wheel; chmod 0440 /etc/sudoers.d/wheel; visudo -c", "SV_OWNER_CONFIGURED", 60);
            await Step("setup-desktop xfce", "SV_DESKTOP_INSTALLED", 600);
            Console.WriteLine("Owner account and XFCE installed.");
            await s.Shutdown();
            Require(await s.Exited.WaitAsync(TimeSpan.FromSeconds(60)) == 0, "Shutdown failed.");
        }
        finally { await Finish(s); Environment.SetEnvironmentVariable("SV_OWNER_PASSWORD", null); }
    }
}
