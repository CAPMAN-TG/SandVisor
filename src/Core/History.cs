using System.Text.Json;

namespace SandVisor;

public sealed record History(Guid Machine, Guid Volume, DateTimeOffset End, string Engine, Sample[] Samples);

public static class SessionFiles {
    public static string Preview(this Library lib,Machine m) {
        string path=Path.Combine(lib.Slot(m.Id,m.Active),"console.png");
        lib.CheckPath(path);
        return path;
    }
    public static async Task SavePreview(this Library lib,Session s){
        if(!s.Running)return;
        string path=lib.Preview(s.Machine);
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".png";
        await s.Capture(tmp);
        File.Move(tmp,path,true);
    }
    public static string StatisticsFile(this Library lib,Machine m){
        string path=Path.Combine(lib.Folder(m.Id),"last-session.json");
        lib.CheckPath(path);
        return path;
    }
    public static void SaveHistory(this Library lib,Session s,IEnumerable<Sample> samples){
        var m=s.Machine;
        var summary=new History(m.Id,m.Active,DateTimeOffset.UtcNow,s.EngineVersion,samples.TakeLast(120).ToArray());
        if(summary.Samples.Length==0)return;
        string path=lib.StatisticsFile(m);
        var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        using(var f=File.Open(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            JsonSerializer.Serialize(f,summary,Library.Json);
        File.Move(tmp,path,true);
    }
    public static History? ReadHistory(this Library lib,Machine m){
        string path=lib.StatisticsFile(m);
        var f=new FileInfo(path);
        if(!f.Exists||f.Length>512*1024)return null;
        var history=JsonSerializer.Deserialize<History>(File.ReadAllBytes(path),Library.Json);
        return history!=null && history.Machine==m.Id && history.Samples is {Length:>0 and <=120}
            && history.Samples.All(s=>s!=null && s.Seconds is >=0 and <315360000 && s.CpuPercent is >=0 and <=100)
            ?history:null;
    }
    public static string ReadTail(this Library lib,Machine m,bool engine) {
        string dir=Path.Combine(lib.Folder(m.Id),"logs");
        lib.CheckPath(dir);
        if(!Directory.Exists(dir))return "";
        var path=Directory.EnumerateFiles(dir,engine?"*.engine.log":"*.serial.log")
            .OrderDescending(StringComparer.Ordinal).FirstOrDefault();
        if(path==null)return "";
        lib.CheckPath(path);
        using var f=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(f.Length>65536)f.Position=f.Length-65536;
        using var reader=new StreamReader(f);
        return reader.ReadToEnd().Replace("\0","").Replace("\u001b","␛");
    }
}
