using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace SandVisor.Desktop;

public partial class MachineDialog : Window {
    private readonly Machine? original;
    private readonly Library library;
    private readonly int cpus=Math.Min(64,Environment.ProcessorCount);
    private bool adjusting=true;
    private static readonly Settings Small=new(1,384,128,4,Graphics.Virtio2D);
    public string VmName=>NameInput.Text.Trim();
    public Settings Result {get;private set;}=new();
    public bool InstallLab=>original==null && SourceChoice.SelectedIndex==0;
    private Graphics Adapter=>(Graphics)GraphicsInput.SelectedIndex;
    private int Video=>VideoInput.SelectedValue is int n?n:128;
    public MachineDialog(Library lib,Machine? machine,Settings? initial=null){
        original=machine;library=lib;
        InitializeComponent();
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-36);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-24);
        bool lab=machine?.Lab??(initial==null && File.Exists(lib.InstallMedia));
        var s=machine?.Settings??initial??(lab?Small:Settings.Profile(false));
        if(machine!=null){
            Title=Heading.Text="Machine settings";SaveBtn.Content="Save changes";
            SourceChoice.IsEnabled=false;
            StorageHint.Text=$"Current disk is {s.DiskGiB} GiB. Expanding it saves a snapshot first. Partitions stay the same size.";
        }
        HostInfo.Text=$"{cpus} logical processors  ·  {Host.TotalRam/1024.0:N1} GiB usable RAM  ·  WHPX {(Host.WHpx?"available":"unavailable")}";
        NameInput.Text=machine?.Name??(initial?.Iso is string iso?Path.GetFileNameWithoutExtension(iso):lab?"Alpine Linux":"Linux");
        SourceChoice.SelectedIndex=lab?0:1;
        CpuInput.ItemsSource=Enumerable.Range(1,cpus).ToArray();
        Preset.SelectedIndex=machine!=null?0:lab?1:2;
        Fill(s);
        FirmwareInput.SelectedIndex=(int)s.Firmware;
        EngineInput.SelectedIndex=machine==null&&!Host.WHpx?1:(int)s.Accelerator;
        NetworkInput.SelectedIndex=(int)s.Network;
        SetMedia(s.Iso,s.BootIso);
        adjusting=false;ShowSource();Guide();
        Loaded+=(_,_)=>{NameInput.Focus();NameInput.SelectAll();};
    }
    private void Fill(Settings s){
        CpuInput.SelectedItem=Math.Min(cpus,s.Cpu);
        MemoryInput.Text=s.Memory.ToString();
        DiskInput.Text=Math.Max(s.DiskGiB,original?.Settings.DiskGiB??1).ToString();
        GraphicsInput.SelectedIndex=(int)s.Graphics;
        UpdateGpu(s.Video);
    }
    private void ProfileChanged(object sender,SelectionChangedEventArgs e){
        if(adjusting||Preset.SelectedIndex<=0)return;
        adjusting=true;
        Fill(Preset.SelectedIndex==1?Small:Settings.Profile(Preset.SelectedIndex==3));
        adjusting=false;Guide();
    }
    private void AllocationChanged(object sender,RoutedEventArgs e){
        if(adjusting)return;
        Preset.SelectedIndex=0;Guide();
    }
    private void SourceChanged(object sender,SelectionChangedEventArgs e){
        if(adjusting)return;
        ShowSource();
        if(original==null && (NameInput.Text=="Alpine Linux"||NameInput.Text=="Linux"))
            NameInput.Text=InstallLab?"Alpine Linux":"Linux";
        if(Preset.SelectedIndex!=0)Preset.SelectedIndex=InstallLab?1:2;
    }
    private void ShowSource(){
        LabCard.Visibility=InstallLab?Visibility.Visible:Visibility.Collapsed;
        Optical.Visibility=InstallLab?Visibility.Collapsed:Visibility.Visible;
        FirmwareInput.IsEnabled=!(InstallLab||original?.Lab==true);
        if(!FirmwareInput.IsEnabled)FirmwareInput.SelectedIndex=0;
        NetworkInput.IsEnabled=FirmwareInput.IsEnabled;
        if(!NetworkInput.IsEnabled)NetworkInput.SelectedIndex=0;
    }
    private void GpuChanged(object sender,SelectionChangedEventArgs e){
        if(adjusting)return;
        adjusting=true;UpdateGpu(Video);Preset.SelectedIndex=0;adjusting=false;Guide();
    }
    private void UpdateGpu(int selected){
        var options=Settings.VideoSizes.Where(n=>Adapter!=Graphics.Standard||n<=512).ToArray();
        VideoInput.ItemsSource=options.Select(n=>new {Value=n,Label=n<1024?n+" MiB":n/1024+" GiB"}).ToArray();
        VideoInput.SelectedValue=options.Contains(selected)?selected:options.Last();
        VideoTitle.Text=Adapter switch {
            Graphics.Qxl or Graphics.Virgl=>"QXL surface memory", Graphics.Standard=>"VGA framebuffer", _=>"Resource budget"};
        GraphicsHint.Text=Adapter switch {
            Graphics.Virgl=>"QXL drives the console. A separate VirtIO render node provides experimental OpenGL for compatible Linux guests. The memory value applies only to QXL.",
            Graphics.Qxl=>"Host RAM exposed on a 64-bit PCI BAR, plus 64 MiB for the primary display. Large tiers require a compatible driver. No physical GPU memory is assigned.",
            Graphics.Standard=>"A guest-visible framebuffer backed by host RAM. No 3D acceleration.",
            _=>"Dynamic 2D resource limit. Supports live guest resizing with the included Linux lab. This adapter has no fixed VRAM pool."};
    }
    private void Guide(){
        if(!int.TryParse(MemoryInput.Text,out int memory))return;
        var (ram,commit)=Host.Memory();
        bool tight=commit<memory+Video+1152 || ram<memory+Video+512;
        Capacity.Foreground=tight?Brushes.SaddleBrown:(Brush)FindResource("Sub");
        Capacity.Text=$"Available now   {ram:N0} MiB RAM  ·  {commit:N0} MiB commit"+
            (tight?"\nLimited headroom. Reduce allocations to avoid paging or a refused start.":"");
    }
    private void SetMedia(string? path,bool boot){
        IsoInput.Text=path??"No ISO attached";
        IsoInput.Tag=path;IsoInput.ToolTip=path;
        BootFirst.IsChecked=boot;BootFirst.IsEnabled=RemoveIso.IsEnabled=path!=null;
        IsoInput.CaretIndex=IsoInput.Text.Length;
        IsoInput.ScrollToEnd();
    }
    private void PickIso(object sender,RoutedEventArgs e){
        var pick=new OpenFileDialog{Title="Select a bootable Linux ISO",Filter="ISO disk images (*.iso)|*.iso",CheckFileExists=true};
        if(pick.ShowDialog(this)==true)SetMedia(pick.FileName,true);
    }
    private void ClearIso(object sender,RoutedEventArgs e)=>SetMedia(null,false);
    private static int Number(string field,string value){
        if(!int.TryParse(value,out var n))throw new ArgumentException($"Enter a whole number for {field}.");
        return n;
    }
    private void Save(object sender,RoutedEventArgs e){
        try{
            Library.RequireName(VmName);
            if(InstallLab&&!File.Exists(library.InstallMedia))throw new FileNotFoundException("The Alpine lab image is missing. Choose a custom ISO.");
            string? iso=InstallLab?null:IsoInput.Tag as string;
            if(iso!=null&&!File.Exists(iso))throw new FileNotFoundException("The ISO file is missing. Eject it or choose another file.");
            var settings=new Settings((int)(CpuInput.SelectedItem??1),Number("RAM",MemoryInput.Text),Video,
                Number("disk capacity",DiskInput.Text),Adapter,(Firmware)FirmwareInput.SelectedIndex,
                (Accelerator)EngineInput.SelectedIndex,(Network)NetworkInput.SelectedIndex,iso,!InstallLab && BootFirst.IsChecked==true);
            settings.Check();
            if(settings.DiskGiB<(original?.Settings.DiskGiB??1))throw new InvalidDataException("Shrinking the virtual disk is unsupported.");
            if(InstallLab&&settings.DiskGiB>1024)throw new InvalidDataException("The lab installer supports disks of up to 1024 GiB.");
            Result=settings;DialogResult=true;
        }catch(Exception ex){ErrorText.Text=ex.Message;}
    }
}
