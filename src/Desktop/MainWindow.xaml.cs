using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SandVisor.Desktop;

public partial class MainWindow : Window {
    private readonly Library lib;
    private readonly SandManagerService sandManager;
    private readonly DispatcherTimer clock=new(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(1)};
    private readonly DispatcherTimer frames=new(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(33)};
    private readonly List<Sample> samples=[];
    private readonly List<MachineRow> rows=[];
    private readonly long total=Host.TotalRam;
    private readonly bool whpx=Host.WHpx;
    private record MachineRow(Machine Vm,string Status,Brush Dot) { public string Name=>Vm.Name; }
    private Machine? vm;
    private Session? session;
    private bool trash,busy,picking,paused,powerRequested,sampling,fullscreen;
    private bool active=>session!=null && vm?.Id==session.Machine.Id;
    private bool Locked=>vm!=null && !active && lib.IsLocked(vm.Id);
    private bool Available=>vm!=null && !active && !busy && !trash && !Locked;
    private static Visibility Vis(bool yes)=>yes?Visibility.Visible:Visibility.Collapsed;
    private static Brush Hue(string hex)=>(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
    private Brush Theme(string key)=>(Brush)FindResource(key);
    private static string MiB(int n)=>n>=1024 && n%1024==0?$"{n/1024} GiB":$"{n:N0} MiB";
    private static string Size(long n)=>n switch {
        >=1073741824=>$"{n/1073741824.0:N2} GiB",>=1048576=>$"{n/1048576.0:N1} MiB",
        >=1024=>$"{n/1024.0:N0} KiB",_=>$"{n:N0} B"};
    private static string Duration(double seconds)=>TimeSpan.FromSeconds(seconds).ToString(seconds>=86400?@"d\.hh\:mm\:ss":@"hh\:mm\:ss");
    public MainWindow(Library l) {
        lib=l;
        sandManager=new SandManagerService(l.Root);
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-24);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-20);
        clock.Tick+=Update;
        frames.Tick+=Paint;
        Closed+=(_,_)=>{clock.Stop();frames.Stop();};
        SizeChanged+=(_,_)=>{
            if(fullscreen)return;
            WorkArea.Margin=ActualWidth<1050?new Thickness(18,18,16,12):new Thickness(30,25,30,18);
            Shell.ColumnDefinitions[0].Width=new GridLength(ActualWidth<1060?204:242);
        };
    }
    private void OnLoaded(object sender,RoutedEventArgs e){
        HostLabel.Text=Host.Processor.Replace("(R)","").Replace("(TM)","").Replace(" CPU","").Replace("Intel Core Ultra","Core Ultra");
        HostLabel.ToolTip=Host.Processor+"  ·  "+Environment.ProcessorCount+" logical processors";
        WhpxLabel.Text=whpx?"WHPX available":"WHPX unavailable";
        WhpxDot.Fill=whpx?Theme("Mint"):Brushes.Goldenrod;
        clock.Start();UpdateHost();Refresh();
        if(!File.Exists(lib.Qemu))Note("QEMU is missing. Stage the runtime in the project folder before starting a VM.");
    }
    private void UpdateHost(){
        var (ram,commit)=Host.Memory();
        HostRam.Text=$"{ram/1024.0:N1} of {total/1024.0:N1} GiB available";
        HostRam.ToolTip=$"{commit:N0} MiB of available commit";
        RamFill.Width=RamMeter.ActualWidth*Math.Clamp(1-ram/(double)total,0,1);
    }
    private void Note(string message){
        NoticeText.Text=message.Length>530?message[..530]+"…":message;
        NoticeText.ToolTip=message;NoticeBox.Visibility=Vis(!fullscreen && message.Length>0);
    }
    private void HideNote(object s,RoutedEventArgs e)=>Note("");
    private bool Confirm(string msg,string title)=>MessageBox.Show(this,msg,title,MessageBoxButton.YesNo,
        MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    private async Task Operate(string progress,Func<Task> task){
        if(busy)return;
        busy=true;Note("");SetControls();
        Mouse.OverrideCursor=Cursors.AppStarting;
        try{
            Uptime.Text=progress;
            await task();
        }catch(Exception ex){Note(ex.Message);}
        finally{
            busy=false;Mouse.OverrideCursor=null;
            SetControls();
        }
    }
    private void Refresh(Guid? id=null,bool keepTab=false){
        id??=vm?.Id;
        try{
            var items=lib.List(trash);
            var warnings=lib.Issues.ToArray();
            rows.Clear();
            foreach(var m in items)rows.Add(Row(m));
            var selected=rows.FirstOrDefault(r=>r.Vm.Id==id)??rows.FirstOrDefault();
            picking=true;
            MachineList.ItemsSource=rows.ToArray();
            MachineList.SelectedItem=selected;
            picking=false;
            LibraryLabel.Text=(trash?"DELETED":"MACHINES")+"   "+rows.Count;
            TrashLabel.Text=trash?"Back to machines":"Recently deleted";
            Select(selected?.Vm,keepTab);
            if(warnings.Length>0)Note($"Skipped {warnings.Length} invalid machine(s). {warnings[0]}");
        }catch(Exception ex){picking=false;Note(ex.Message);}
    }
    private MachineRow Row(Machine m){
        if(trash)return new(m,"Deleted",Hue("#D0A761"));
        if(session?.Machine.Id==m.Id){
            if(paused)return new(m,"Paused",Hue("#F1BC64"));
            if(powerRequested)return new(m,"Shutting down",Hue("#8AC7D5"));
            return new(m,"Running",Hue("#36CFA1"));
        }
        if(lib.IsLocked(m.Id))return new(m,"In use elsewhere",Hue("#F1BC64"));
        return new(m,"Powered off",Hue("#92A6BD"));
    }
    private void UpdateRow(){
        if(vm==null)return;
        var item=Row(vm);
        int idx=rows.FindIndex(r=>r.Vm.Id==vm.Id);
        if(idx>=0 && rows[idx].Status!=item.Status){
            rows[idx]=item;
            picking=true;MachineList.ItemsSource=rows.ToArray();MachineList.SelectedItem=item;picking=false;
        }
        StateDot.Fill=item.Dot;StateText.Text=item.Status;
    }
    private void SetControls(){
        bool idle=!busy && session==null;
        NewBtn.IsEnabled=idle;
        TrashBtn.IsEnabled=idle;
        MachineList.IsEnabled=!busy;
        EmptyAction.IsEnabled=idle;
        bool editable=Available;
        EditBtn.IsEnabled=editable;EditBtn.Visibility=Vis(!active&&!trash);
        SnapBtn.IsEnabled=SnapshotName.IsEnabled=editable;
        MediaButton.IsEnabled=editable;
        RunBtn.IsEnabled=!busy&&(trash||active&&!powerRequested||session==null&&editable);
        RunText.Text=trash?"Recover":active?powerRequested?"Stopping…":"Shut down":"Start";
        RunIcon.Text=trash?"\uE777":active?"\uE7E8":"\uE768";
        MoreBtn.IsEnabled=!busy;
        EjectItem.IsEnabled=editable && vm?.Settings.Iso!=null;
        ResetItem.IsEnabled=active&&!paused;
        OffItem.IsEnabled=active;
        DeleteItem.IsEnabled=editable;
        MoreBtn.Visibility=Vis(!trash);
        PauseBtn.Visibility=Vis(active);PauseBtn.IsEnabled=!busy&&!powerRequested;
        PauseBtn.Content=paused?"Resume":"Pause";
        OpenViewBtn.IsEnabled=!trash;
        FullBtn.IsEnabled=active;
        CaptureBtn.IsEnabled=active&&!busy;
        CadBtn.IsEnabled=active&&!paused&&!busy;
        SizeBtn.IsEnabled=active;
        if(!busy)Uptime.Text=active?"Uptime   "+Duration(session!.Elapsed):session!=null?"Other VM running":"";
        UpdateRow();
    }
    private void Select(Machine? machine,bool keepTab){
        if(machine?.Id!=vm?.Id)ReleaseInput();
        vm=machine;
        if(!keepTab || trash)OverviewTab.IsChecked=true;
        EmptyPanel.Visibility=Vis(vm==null);Header.Visibility=Vis(vm!=null);
        Tabs.Visibility=Vis(vm!=null&&!trash);
        SetControls();UpdateTab();
        if(vm==null){
            EmptyTitle.Text=trash?"No deleted machines":"Create your first machine";
            EmptyDescription.Text=trash?"Machines you delete are kept here until you recover them.":"Start with the included Alpine Linux lab or install a Linux distribution from an ISO.";
            EmptyAction.Content=trash?"Back to machines":"New machine";
            return;
        }
        var cfg=vm.Settings;
        TitleText.Text=vm.Name;TitleText.ToolTip=vm.Name;
        VmType.Text=trash?"Recover to use this machine":$"{(vm.Lab?"Alpine Linux":"x86-64")}  ·  {cfg.EngineName}";
        Hardware.Children.Clear();
        Spec("Processor",cfg.Cpu+" vCPU"+(cfg.Cpu==1?"":"s"));
        Spec("Memory",MiB(cfg.Memory));
        Spec("Display",cfg.GpuName);
        Spec(cfg.Graphics==Graphics.Virtio2D?"2D budget":cfg.Graphics is Graphics.Qxl or Graphics.Virgl?"Surface RAM":"Video memory",MiB(cfg.Video),"Virtual graphics use host system memory.");
        Spec("Storage",cfg.DiskGiB+" GiB  ·  Dynamic");
        Spec("Firmware",cfg.Firmware==Firmware.Bios?"BIOS":"UEFI");
        Spec("Network",cfg.Network==Network.Nat?"User-mode NAT":"Offline");
        DiskName.Text=cfg.Iso==null?"No ISO attached":Path.GetFileName(cfg.Iso);
        DiskName.ToolTip=cfg.Iso;
        string label=cfg.BootIso?"ISO first":"Disk first";
        DiskDetail.Text=trash?"Disk and snapshots retained":label+"  ·  "+DiskInfo(vm);
        SnapshotName.Text="Snapshot "+(vm.Snapshots.Length+1);
        LoadSnapshots();
        ShowFrame();
    }
    private string DiskInfo(Machine m){
        try{return Size(lib.DiskBytes(m))+" qcow2 file";}
        catch(IOException){return "Disk unavailable";}
    }
    private void Spec(string title,string value,string? tip=null){
        var p=new DockPanel{VerticalAlignment=VerticalAlignment.Center,ToolTip=tip};
        var text=new TextBlock{Text=value,FontSize=13,FontWeight=FontWeights.SemiBold};
        DockPanel.SetDock(text,Dock.Right);p.Children.Add(text);
        p.Children.Add(new TextBlock{Text=title,FontSize=13,Foreground=Theme("Sub"),TextTrimming=TextTrimming.CharacterEllipsis});
        Hardware.Children.Add(p);
    }
    private void ChooseVm(object sender,SelectionChangedEventArgs e){
        if(!picking && IsLoaded && MachineList.SelectedItem is MachineRow row){
            Note("");Select(row.Vm,false);
        }
    }
    private void Reload(object sender,RoutedEventArgs e){if(!busy){Note("");Refresh(keepTab:true);}}
    private void OpenSandManager(object sender,RoutedEventArgs e){
        var page=new SandManagerWindow(sandManager){Owner=this};
        page.CreateRequested+=CreateFromSandManager;
        page.Show();
    }
    private async void CreateFromSandManager(string iso,IsoOffer? offer,bool bootAfter){
        if(busy||session!=null){Note("Shut down the running guest before creating and starting another machine.");return;}
        if(offer is null && MessageBox.Show(this,"This imported ISO has no publisher checksum in SandManager. Create the VM anyway? It will be attached as an explicitly selected, unverified boot image.","Unverified ISO",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{
            var starter=offer??new IsoOffer("imported","Imported ISO","Local file","Unknown","x86_64",iso,"","",new FileInfo(iso).Length,Path.GetFileName(iso),"",false,2,2048,128,Graphics.Qxl,24);
            var settings=new Settings(starter.Cpu,starter.MemoryMiB,starter.VideoMiB,starter.DiskGiB,starter.Graphics,Firmware.Bios,
                whpx?Accelerator.Whpx:Accelerator.Tcg,Network.Nat,iso,true);
            var dialog=new MachineDialog(lib,null,settings){Owner=this};
            if(dialog.ShowDialog()!=true)return;
            await Operate("Creating VM disk…",async ()=>{
                var created=await lib.Create(dialog.VmName,dialog.Result);
                trash=false;Refresh(created.Id);
                if(bootAfter)await StartCreatedMachine(created);
            });
        }catch(Exception ex){Note(ex.Message);}
    }
    private void EmptyClick(object sender,RoutedEventArgs e){
        if(trash)ShowDeleted(sender,e);else NewMachine(sender,e);
    }
    private void ShowDeleted(object sender,RoutedEventArgs e){
        if(session!=null||busy)return;
        trash=!trash;Note("");Refresh();
    }
    private void TabChanged(object sender,RoutedEventArgs e){if(IsLoaded)UpdateTab();}
    private void UpdateTab(){
        bool console=vm!=null && ConsoleTab.IsChecked==true&&!trash;
        Overview.Visibility=Vis(vm!=null && OverviewTab.IsChecked==true);
        ConsolePanel.Visibility=Vis(console);
        ActivityPanel.Visibility=Vis(vm!=null && ActivityTab.IsChecked==true&&!trash);
        SnapshotsPanel.Visibility=Vis(vm!=null && SnapTab.IsChecked==true&&!trash);
        if(!console)ReleaseInput();
        if(console&&active)Dispatcher.BeginInvoke(()=>Screen.Focus(),DispatcherPriority.Input);
        if(ActivityPanel.IsVisible || Overview.IsVisible)RenderActivity();
        frames.Interval=TimeSpan.FromMilliseconds(console?33:260);
        if(active && (console||OverviewTab.IsChecked==true))frames.Start();else frames.Stop();
    }

    private async void NewMachine(object sender,RoutedEventArgs e){
        if(busy||session!=null)return;
        var dialog=new MachineDialog(lib,null){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        await Operate("Creating disk…",async ()=>{
            var created=await lib.Create(dialog.VmName,dialog.Result,dialog.InstallLab);
            trash=false;Refresh(created.Id);
            if(created.Lab)Note("Start the machine to install Alpine Linux on its new disk. This happens once.");
        });
    }
    private async void EditMachine(object sender,RoutedEventArgs e){
        if(!Available||vm==null)return;
        var machine=vm;
        var dialog=new MachineDialog(lib,machine){Owner=this};
        if(dialog.ShowDialog()!=true)return;
        await Operate("Saving…",async ()=>{
            var updated=await lib.Edit(machine,dialog.VmName,dialog.Result);
            Refresh(updated.Id);
            if(updated.Settings.DiskGiB>machine.Settings.DiskGiB)
                Note("The virtual disk is larger. Expand the partition and filesystem inside the guest to use the new space. The previous disk is in Snapshots.");
        });
    }
    private async void Eject(object sender,RoutedEventArgs e){
        if(!Available||vm==null)return;
        var m=vm;
        await Operate("Ejecting…",async ()=>{
            await lib.Edit(m,m.Name,m.Settings with {Iso=null,BootIso=false});Refresh(m.Id);
        });
    }
    private void DeleteMachine(object sender,RoutedEventArgs e){
        if(!Available||vm==null)return;
        if(!Confirm($"Move “{vm.Name}” to Recently deleted?\n\nSandVisor keeps the virtual disk and snapshots. You can recover the machine later.","Delete machine"))return;
        try{lib.Move(vm,true);Refresh();Note("Machine moved to Recently deleted. Its files are still on disk.");}
        catch(Exception ex){Note(ex.Message);}
    }
    private void OpenFolder(object sender,RoutedEventArgs e){
        if(vm==null)return;
        try{
            var folder=lib.Folder(vm.Id,trash);
            if(!Directory.Exists(folder))throw new DirectoryNotFoundException("Machine folder unavailable.");
            Process.Start(new ProcessStartInfo(folder){UseShellExecute=true,Verb="open"});
        }catch(Exception ex){Note(ex.Message);}
    }
    private static void Popup(Button btn){
        btn.ContextMenu.PlacementTarget=btn;
        btn.ContextMenu.Placement=PlacementMode.Bottom;
        btn.ContextMenu.IsOpen=true;
    }
    private void ShowActions(object sender,RoutedEventArgs e)=>Popup(MoreBtn);
    private async void TakeSnapshot(object sender,RoutedEventArgs e){
        if(!Available||vm==null)return;
        var m=vm;
        await Operate("Copying disk…",async ()=>{
            var saved=await lib.Snapshot(m,SnapshotName.Text);
            Refresh(saved.Id,true);
        });
    }
    private async void RestoreSnapshot(object sender,RoutedEventArgs e){
        if(!Available||vm==null)return;
        var snap=(Checkpoint)((Button)sender).Tag;
        var m=vm;
        if(!Confirm($"Restore “{snap.Label}” on {m.Name}?\n\nYour current disk and settings will be saved as a new snapshot first.","Restore snapshot"))return;
        await Operate("Restoring…",async ()=>{
            await lib.Restore(m,snap.Slot);
            Refresh(m.Id,true);
        });
    }
    private void LoadSnapshots(){
        if(vm==null||trash)return;
        SnapHelp.Text=active||Locked?"Shut down the guest to create or restore a snapshot.":"Restoring also preserves your current disk as a new snapshot.";
        SnapCount.Text=vm.Snapshots.Length switch{0=>"No snapshots yet",1=>"1 snapshot",var n=>$"{n} snapshots"};
        SnapshotCards.Children.Clear();
        foreach(var snap in vm.Snapshots.Reverse()){
            var b=new Border{Style=(Style)FindResource("Card"),Margin=new Thickness(0,0,0,10)};
            var p=new DockPanel();
            var restore=new Button{Content="Restore",Tag=snap,VerticalAlignment=VerticalAlignment.Center,IsEnabled=!active&&!Locked};
            restore.Click+=RestoreSnapshot;DockPanel.SetDock(restore,Dock.Right);p.Children.Add(restore);
            var desc=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,15,0)};
            desc.Children.Add(new TextBlock{Text=snap.Label,TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=FontWeights.SemiBold});
            desc.Children.Add(new TextBlock{Text=$"{snap.When.LocalDateTime:g}  ·  {snap.Settings.DiskGiB} GiB disk  ·  {MiB(snap.Settings.Memory)} RAM  ·  {snap.Settings.GpuName}",
                Foreground=Theme("Sub"),FontSize=12,Margin=new Thickness(0,5,0,0),TextWrapping=TextWrapping.Wrap});
            p.Children.Add(desc);b.Child=p;SnapshotCards.Children.Add(b);
        }
    }

    private async void PowerButton(object sender,RoutedEventArgs e){
        if(vm==null||busy)return;
        var machine=vm;
        if(trash){
            try{lib.Move(machine,false);trash=false;Refresh(machine.Id);}
            catch(Exception ex){Note(ex.Message);}
            return;
        }
        if(active && session is {} current){
            await Operate("Sending ACPI…",async ()=>{
                if(paused){await current.Resume();paused=false;}
                await current.Shutdown();
                if(session!=current)return;
                powerRequested=true;
                _=CheckShutdown(current);
            });
            return;
        }
        if(session!=null || !Available)return;
        await Operate("Connecting…",async ()=>{
            await StartCreatedMachine(machine);
        });
    }
    private async Task StartCreatedMachine(Machine machine){
        var s=await Task.Run(()=>lib.Start(machine));
        session=s;paused=powerRequested=false;
        frame=null;displayed=-1;
        samples.Clear();
        _=Observe(s);
        if(session!=s)return;
        Refresh(s.Machine.Id);
        ConsoleTab.IsChecked=true;
    }
    private async Task CheckShutdown(Session s){
        await Task.Delay(TimeSpan.FromSeconds(25));
        if(s==session && s.Running && powerRequested){
            powerRequested=false;SetControls();
            Note("The guest is still running. Shut down inside the guest or try the power button again. Force power off may lose unsaved work.");
        }
    }
    private async Task Observe(Session s){
        string message="";
        try{
            int rc=await s.Exited;
            if(rc!=0)message=$"The VM process exited with code {rc}. "+s.Diagnostics;
            lib.SaveHistory(s,samples);
        }catch(Exception ex){message=ex.Message;}
        finally{
            if(fullscreen)ChangeFull(false);
            frames.Stop();ReleaseInput();
            session=null;paused=powerRequested=false;
            frame=null;displayed=-1;ScreenImage.Source=null;
            Refresh(vm?.Id);
            try{await s.DisposeAsync();}catch(Exception ex){message=ex.Message;}
            if(message.Length>0)Note(message);
            else Note("");
        }
    }
    private async void TogglePause(object sender,RoutedEventArgs e){
        if(!active || session is not {} s || busy)return;
        ReleaseInput();
        await Operate("Updating…",async ()=>{
            if(paused)await s.Resume();else await s.Pause();
            if(s==session)paused=(await s.Sample()).State=="paused";
            if(active && ConsolePanel.IsVisible&&!paused)Screen.Focus();
        });
    }
    private async void ResetGuest(object sender,RoutedEventArgs e){
        if(!active||session is not {} s||busy||!Confirm("Restart the guest immediately? Unsaved files may be lost.","Restart machine"))return;
        await Operate("Restarting…",async ()=>{await s.Restart();powerRequested=false;});
    }
    private async void ForceOff(object sender,RoutedEventArgs e){
        if(!active||session is not {} s||busy||!Confirm("Cut power to the guest? This can cause data loss and filesystem damage. Use Shut down when possible.","Force power off"))return;
        await Operate("Powering off…",s.PowerOff);
    }
    private void OnClosing(object? sender,CancelEventArgs e){
        if(session==null&&!busy)return;
        e.Cancel=true;
        if(fullscreen)ChangeFull(false);
        if(session!=null){
            Refresh(session.Machine.Id,true);
            Note("Shut down the running machine before closing SandVisor. You can minimize the window while it runs.");
        }else Note("Wait for the current operation to finish before closing.");
    }
}
