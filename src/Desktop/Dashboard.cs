using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SandVisor.Desktop;

public partial class MainWindow {
    private async void Update(object? sender,EventArgs e){
        try{
            UpdateHost();
            if(session is not {} s||sampling||busy||!s.Running)return;
            sampling=true;
            try{
                var sample=await s.Sample();
                if(session!=s)return;
                if(samples.Count>=120)samples.RemoveAt(0);
                samples.Add(sample);
                bool stopped=sample.State=="paused";
                if(paused!=stopped){paused=stopped;SetControls();}
                if(!active)return;
                Uptime.Text="Uptime   "+Duration(sample.Seconds);
                if(Overview.IsVisible || ActivityPanel.IsVisible)RenderActivity();
                if(s.Display?.Error is {} error && !powerRequested)
                    Note("Display connection closed. "+error+" You can still request shutdown.");
            }finally{sampling=false;}
        }catch(Exception ex){
            if(session is {Running:true})Note(ex.Message);
        }
    }
    private void RenderActivity(){
        if(vm==null)return;
        History? last=null;
        if(!active&&!trash){
            try{last=lib.ReadHistory(vm);}
            catch(Exception ex){Note("Last session statistics unavailable. "+ex.Message);}
        }
        Sample[] data=active?samples.ToArray():last?.Samples??[];
        var latest=data.LastOrDefault();
        ChartMeta.Text=active?"Live  ·  Up to two minutes":last!=null?$"Last session  ·  {last.End.LocalDateTime:g}":"No recorded session";
        CpuTrace.Set(data.Select(s=>s.CpuPercent),2);
        MemTrace.Set(data.Select(s=>s.Resident/1048576.0),32);
        var throughput=data.Select((s,i)=>{
            var p=i==0?null:data[i-1];
            long bytes=s.DiskRead+s.DiskWrite-(p?.DiskRead??0)-(p?.DiskWrite??0);
            return Math.Max(bytes/Math.Max(.05,s.Seconds-(p?.Seconds??0)),0);
        }).ToArray();
        DiskTrace.Set(throughput,65536);
        CpuText.ToolTip="QEMU CPU time as a percentage of all logical processors";
        MemoryText.ToolTip="QEMU working set on this host";
        DiskText.ToolTip="Combined virtual hard disk reads and writes per second";
        CpuText.Text=latest==null?"—":$"{latest.CpuPercent:N1}%";
        MemoryText.Text=latest==null?"—":Size(latest.Resident);
        DiskText.Text=latest==null?"—":Size((long)throughput[^1])+"/s";
        Details.Children.Clear();
        Metric(active?"Process":"Engine",active?$"QEMU  ·  PID {session!.Pid}":last!=null?"QEMU "+last.Engine:"—");
        Metric("Duration",latest!=null?Duration(latest.Seconds):"—");
        Metric("Private bytes",latest!=null?Size(latest.Private):"—");
        Metric("Threads",latest?.Threads.ToString()??"—");
        Metric("Disk read",latest!=null?Size(latest.DiskRead):"—");
        Metric("Disk written",latest!=null?Size(latest.DiskWrite):"—");
        if(ActivityPanel.IsVisible)UpdateLog();
    }
    private void Metric(string label,string value){
        var p=new StackPanel{Margin=new Thickness(4,7,6,7)};
        p.Children.Add(new TextBlock{Text=label,FontSize=12,Foreground=Theme("Sub")});
        p.Children.Add(new TextBlock{Text=value,FontSize=15,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,3,0,0),TextTrimming=TextTrimming.CharacterEllipsis});
        Details.Children.Add(p);
    }
    private void ChangeLog(object sender,SelectionChangedEventArgs e){if(IsLoaded)UpdateLog();}
    private void UpdateLog(){
        if(vm==null||trash)return;
        try{
            string text=lib.ReadTail(vm,LogChoice.SelectedIndex==1);
            if(string.IsNullOrWhiteSpace(text))text=LogChoice.SelectedIndex==1?"No engine messages.":"No serial output. The guest must use COM1 to send messages here.";
            if(LogBody.Text==text)return;
            bool bottom=LogBody.VerticalOffset+2>=LogBody.ExtentHeight-LogBody.ViewportHeight;
            double scroll=LogBody.VerticalOffset;
            LogBody.Text=text;
            if(bottom)LogBody.ScrollToEnd();else LogBody.ScrollToVerticalOffset(scroll);
        }catch(IOException){LogBody.Text="Waiting for log access…";}
        catch(UnauthorizedAccessException){LogBody.Text="Log access unavailable.";}
    }
}
