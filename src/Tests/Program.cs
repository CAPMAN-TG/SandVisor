using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SandVisor;
using SandVisor.Desktop;

static class Tests {
    private static string output="";
    private static StreamWriter log=null!;
    private static void Report(string text){Console.WriteLine(text);log.WriteLine(text);}
    private static void Ensure(bool value,string label){
        if(!value)throw new InvalidOperationException(label);
        Report("PASS  "+label);
    }
    private static async Task Reject(Func<Task> item,string label){
        try{await item();}
        catch(Exception ex)when(ex is FileNotFoundException or InvalidDataException or ArgumentException or IOException or InvalidOperationException){
            Report("PASS  rejected "+label+"   "+ex.Message);return;
        }
        throw new InvalidOperationException("Unexpectedly accepted "+label);
    }
    private static async Task Until(Func<bool> condition,int seconds,string failure){
        var watch=Stopwatch.StartNew();
        while(!condition()){
            if(watch.Elapsed.TotalSeconds>seconds)throw new TimeoutException(failure);
            await Task.Delay(100);
        }
    }
    private static T Control<T>(Window window,string name)where T:FrameworkElement =>
        (T)(window.FindName(name)??throw new InvalidOperationException("Missing "+name));
    private static void Click(Window w,string name){
        var btn=Control<ButtonBase>(w,name);
        if(!btn.IsEnabled)throw new InvalidOperationException("Disabled "+name);
        btn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent,btn));
    }
    private static async Task Render(Window window,string name){
        await Task.Delay(210);
        window.UpdateLayout();
        var visual=(FrameworkElement)window.Content;
        int w=(int)Math.Ceiling(visual.ActualWidth),h=(int)Math.Ceiling(visual.ActualHeight);
        var target=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        target.Render(visual);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
        using var file=File.Create(Path.Combine(output,name+".png"));
        encoder.Save(file);
        Report($"Frame {name}  {w} x {h}  {file.Length} bytes");
    }
    private static void CompareDisplay(Window w,string preview){
        var bitmap=(BitmapSource)Control<Image>(w,"ScreenImage").Source;
        using var input=File.OpenRead(preview);
        var png=new PngBitmapDecoder(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        var capture=new FormatConvertedBitmap(png.Frames[0],PixelFormats.Bgr32,null,0);
        int width=capture.PixelWidth,height=capture.PixelHeight,stride=width*4;
        Ensure(width==bitmap.PixelWidth && height==bitmap.PixelHeight,"console and independent capture dimensions");
        var live=new byte[stride*height];
        var saved=new byte[stride*height];
        bitmap.CopyPixels(live,stride,0);
        capture.CopyPixels(saved,stride,0);
        int errors=0,lit=0;
        for(int i=0;i<live.Length;i+=4){
            if(live[i]!=saved[i]||live[i+1]!=saved[i+1]||live[i+2]!=saved[i+2])errors++;
            if(saved[i]!=0||saved[i+1]!=0||saved[i+2]!=0)lit++;
        }
        Report($"Console {width} x {height}, nonblack pixels {lit}, differing RGB pixels {errors}");
        // An independently composited cursor can occupy a 16 x 16 block.
        Ensure(lit>2000 && errors<=256,"live Windows display matches the guest within cursor tolerance");
    }
    private static void Prepare(Window w){
        w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-12000;w.Top=-12000;
        w.ShowActivated=false;w.ShowInTaskbar=false;
    }
    [STAThread]static int Main(string[] args){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Resources=new ResourceDictionary{Source=new Uri("pack://application:,,,/SandVisor;component/Theme.xaml")};
        var l=new Library(testing:true);
        output=Path.Combine(l.Root,"evidence","windows-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(output);
        using var writer=new StreamWriter(Path.Combine(output,"results.txt")){AutoFlush=true};
        log=writer;
        Report(output);
        app.DispatcherUnhandledException+=(_,e)=>{Report(e.Exception.ToString());e.Handled=true;app.Shutdown(1);};
        app.Startup+=async (_,_)=>{
            try{
                if(args.Contains("--render"))await RenderLibrary(new Library());
                else if(args.Contains("--download-controls"))await SandManagerDownloadControls(l);
                else if(args.Contains("--download"))await SandManagerDownload(l);
                else{
                    await Safety(l);
                    await SandManagerUi(l);
                    await Desktop(l,args.Contains("--offline"));
                }
                Report("COMPLETE");app.Shutdown(0);
            }catch(Exception ex){Report(ex.ToString());app.Shutdown(1);}
        };
        return app.Run();
    }
    private static async Task SandManagerUi(Library l){
        string root=Path.Combine(l.Root,".work","qa","sandmanager-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"catalog"));
        File.Copy(Path.Combine(l.Root,"catalog","compatibility.json"),Path.Combine(root,"catalog","compatibility.json"));
        var manager=new SandManagerService(root);
        Ensure(manager.Compatibility.Count==24,"SandManager compatibility seed includes all 24 distro/desktop checks");
        Ensure(manager.Compatibility.Count(x=>x.Result==CompatibilityResult.PassedLiveBoot)==15,"compatibility database distinguishes 15 live desktop passes");
        Ensure(manager.Compatibility.Count(x=>x.Result==CompatibilityResult.Unconfirmed)==9,"compatibility database keeps 9 incomplete tests unconfirmed");
        Ensure(manager.Compatibility.All(x=>x.TestDate==new DateOnly(2026,12,30)),"compatibility records include exact test date");
        var window=new SandManagerWindow(manager);Prepare(window);window.Show();
        await Until(()=>Control<ItemsControl>(window,"ConfirmedItems").ItemsSource is Array,10,"SandManager catalog did not render after window load");
        var confirmedCards=(Border[])Control<ItemsControl>(window,"ConfirmedItems").ItemsSource;
        var unconfirmedCards=(Border[])Control<ItemsControl>(window,"UnconfirmedItems").ItemsSource;
        Ensure(confirmedCards.Length>0 && confirmedCards.Length<manager.Compatibility.Count(x=>x.Result==CompatibilityResult.PassedLiveBoot),"SandManager groups confirmed configurations into distro cards");
        Ensure(unconfirmedCards.Length>0,"SandManager renders unconfirmed catalog entries");
        var multiDesktop=confirmedCards.Concat(unconfirmedCards).SelectMany(card=>Descendants<ComboBox>(card)).FirstOrDefault(combo=>combo.Items.Count>1);
        Ensure(multiDesktop is not null,"multi-environment distribution exposes a desktop selector");
        var initialEdition=OfferOf(multiDesktop!.SelectedItem);
        multiDesktop.SelectedIndex=(multiDesktop.SelectedIndex+1)%multiDesktop.Items.Count;
        var selectedEdition=OfferOf(multiDesktop.SelectedItem);
        Ensure(initialEdition.Desktop!=selectedEdition.Desktop,"desktop selector changes the selected edition");
        var selectedCard=confirmedCards.Concat(unconfirmedCards).First(card=>Descendants<ComboBox>(card).Contains(multiDesktop));
        var downloadButton=Descendants<Button>(selectedCard).FirstOrDefault(button=>button.Content?.ToString() is "Download" or "No direct source");
        Ensure(downloadButton is not null && ReferenceEquals(downloadButton.Tag,selectedEdition),"download action follows the selected desktop edition");
        await Render(window,"sandmanager-catalog");
        Control<ComboBox>(window,"DesktopFilter").SelectedIndex=1;
        Ensure(((Border[])Control<ItemsControl>(window,"ConfirmedItems").ItemsSource).Length>=1,"SandManager desktop filtering updates the visible catalog");
        window.Close();
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T:DependencyObject {
        if(root is T match)yield return match;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in Descendants<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    private static IsoOffer OfferOf(object row) => (IsoOffer)row.GetType().GetProperty("Offer",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic)!.GetValue(row)!;
    private static async Task SandManagerDownloadControls(Library l){
        string root=Path.Combine(l.Root,".work","qa","download-controls-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"catalog"));
        File.Copy(Path.Combine(l.Root,"catalog","compatibility.json"),Path.Combine(root,"catalog","compatibility.json"));
        File.Copy(Path.Combine(l.Root,"sandmanager-catalog-cache.json"),Path.Combine(root,"sandmanager-catalog-cache.json"));
        var manager=new SandManagerService(root);
        await Until(()=>manager.Offers.Any(x=>x.Id=="debian-live-xfce" && x.Url.Length>0),20,"Cached Debian release did not load");
        var item=manager.Queue(manager.Offers.Single(x=>x.Id=="debian-live-xfce"));
        var window=new SandManagerWindow(manager);Prepare(window);window.Show();
        await Until(()=>Control<ItemsControl>(window,"DownloadItems").ItemsSource is Array,10,"Download list did not render");
        Click(window,"DownloadsButton");
        await Until(()=>manager.Downloads.Single().DownloadedBytes>0,90,"ISO download did not start");
        await Until(()=>Descendants<Button>(Control<ItemsControl>(window,"DownloadItems")).Any(b=>Equals(b.Content,"Pause")),15,"Pause control was not shown");
        Descendants<Button>(Control<ItemsControl>(window,"DownloadItems")).First(b=>Equals(b.Content,"Pause")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Until(()=>manager.Downloads.Single().Status==IsoDownloadStatus.Paused,30,"Pause did not stop transfer");
        long retained=manager.Downloads.Single().DownloadedBytes;
        Ensure(retained>0,"Pause retained downloaded bytes");
        await Until(()=>Descendants<Button>(Control<ItemsControl>(window,"DownloadItems")).Any(b=>Equals(b.Content,"Resume")),15,"Resume control was not shown");
        Descendants<Button>(Control<ItemsControl>(window,"DownloadItems")).First(b=>Equals(b.Content,"Resume")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Until(()=>manager.Downloads.Single().Status==IsoDownloadStatus.Downloading,30,"Resume did not restart transfer");
        await Until(()=>Descendants<Button>(Control<ItemsControl>(window,"DownloadItems")).Any(b=>Equals(b.Content,"Stop")),15,"Stop control was not shown");
        Descendants<Button>(Control<ItemsControl>(window,"DownloadItems")).First(b=>Equals(b.Content,"Stop")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Until(()=>manager.Downloads.Single().Status==IsoDownloadStatus.Canceled,30,"Stop did not cancel transfer");
        Ensure(File.Exists(item.Path+".part"),"Stop preserves partial ISO for retry");
        await Render(window,"sandmanager-download-controls");
        window.Close();
    }
    private static async Task SandManagerDownload(Library l){
        var manager=new SandManagerService(l.Root);
        await manager.RefreshCatalogAsync();
        var debian=manager.Offers.Single(x=>x.Id=="debian-live-xfce");
        Ensure(debian.Url.StartsWith("https://cloudfront.debian.net/",StringComparison.Ordinal)&&debian.Sha256.Length==64,"official Debian release and checksum discovered from publisher manifest");
        var bad=debian with{Id="invalid",Url="http://127.0.0.1/file.iso"};
        try{manager.Queue(bad);throw new InvalidOperationException("Accepted an insecure ISO URL");}
        catch(InvalidDataException){Report("PASS  SandManager rejects non-HTTPS ISO URLs");}
        var queued=manager.Queue(debian);
        Ensure(queued.Status is IsoDownloadStatus.Queued or IsoDownloadStatus.Downloading,"real Debian ISO enters the download queue");
        await Until(()=>manager.Downloads.Any(x=>x.Id==queued.Id&&x.DownloadedBytes>0),90,"ISO download did not report real byte progress");
        var inProgress=manager.Downloads.Single(x=>x.Id==queued.Id);
        Ensure(inProgress.Percent is >0 && inProgress.TotalBytes is >0,"SandManager reports real size and percentage during download");
        manager.Pause(queued.Id);
        await Until(()=>manager.Downloads.Single(x=>x.Id==queued.Id).Status==IsoDownloadStatus.Paused,20,"Pause did not stop the download");
        long retained=manager.Downloads.Single(x=>x.Id==queued.Id).DownloadedBytes;
        Ensure(retained>0,"paused ISO retains its partial bytes");
        manager.Resume(queued.Id);
        await Until(()=>manager.Downloads.Single(x=>x.Id==queued.Id).DownloadedBytes>retained,90,"Range resume did not continue from the partial file");
        manager.Cancel(queued.Id);
        await Until(()=>manager.Downloads.Single(x=>x.Id==queued.Id).Status==IsoDownloadStatus.Canceled,20,"Cancel did not stop the download");
        Report("PARTIAL ISO retained for explicit retry at "+manager.Downloads.Single(x=>x.Id==queued.Id).Path+".part");
        manager.Resume(queued.Id);
        await Until(()=>manager.Downloads.Single(x=>x.Id==queued.Id).Status==IsoDownloadStatus.Complete,7200,"Official Debian XFCE ISO download did not finish");
        var complete=manager.Downloads.Single(x=>x.Id==queued.Id);
        Ensure(complete.Verification==IsoVerification.Verified,"official ISO SHA-256 verified");
        Ensure(File.Exists(complete.Path),"verified ISO is available for VM creation");
        Report("Verified boot image: "+complete.Path+"  "+complete.TotalBytes+" bytes");
    }
    private static async Task Safety(Library l){
        Settings s=new(1,384,128,1);
        await Reject(()=>l.Create(" ",s),"blank VM name");
        await Reject(()=>l.Create("test",s with {Cpu=0}),"zero CPUs");
        await Reject(()=>l.Create("test",s with {DiskGiB=-1}),"invalid disk capacity");
        await Reject(()=>l.Create("test",s with {Memory=301}),"non-aligned RAM");
        await Reject(()=>l.Create("test",s with {Video=4096,Graphics=Graphics.Standard}),"oversize VGA framebuffer");
        await Reject(()=>l.Create("test",s with {Iso="missing.iso",BootIso=true}),"relative ISO");
        await Reject(()=>l.Create("test",s with {BootIso=true}),"absent boot ISO");
        await Reject(()=>l.Create("test",s with {Iso=@"\\network\folder\file.iso"}),"network path");
        var m=await l.Create("Storage test",s with {Firmware=Firmware.Uefi});
        Ensure(l.DiskBytes(m)<4L<<20,"new 1 GiB image is dynamic");
        Ensure(new FileInfo(l.Vars(m)).Length==540672,"private UEFI store");
        var m2=await l.Edit(m,"Storage test 2",m.Settings with {Video=256});
        await Reject(()=>l.Edit(m,"stale",m.Settings),"concurrent stale config");
        var m3=await l.Snapshot(m2,"EFI test");
        var prior=File.ReadAllBytes(l.Vars(m2));
        var changed=prior.ToArray();changed[^1]^=1;
        File.WriteAllBytes(l.Vars(m3),changed);
        var restored=await l.Restore(m3,m3.Snapshots[0].Slot);
        Ensure(File.ReadAllBytes(l.Vars(restored)).SequenceEqual(prior),"independent firmware restore");
        var grown=await l.Edit(restored,restored.Name,restored.Settings with {DiskGiB=2});
        await Reject(()=>l.Edit(grown,grown.Name,grown.Settings with {DiskGiB=1}),"disk shrink");
        string path=l.Disk(grown);
        using(var f=File.Open(path,FileMode.Open,FileAccess.Write,FileShare.None)){
            f.Position=15;f.WriteByte(1);
        }
        await Reject(()=>l.Snapshot(grown,"blocked"),"nonzero backing offset before qemu-img");
        using(var f=File.Open(path,FileMode.Open,FileAccess.Write,FileShare.None)){
            f.Position=15;f.WriteByte(0);
        }
        l.Move(grown,true);
    }
    private static async Task RenderLibrary(Library lib){
        var w=new MainWindow(lib);Prepare(w);w.Show();
        await Render(w,"library");
        w.Width=920;w.Height=580;await Render(w,"compact");
        w.Close();
    }
    private static async Task Desktop(Library l,bool offline){
        var w=new MainWindow(l);Prepare(w);w.Show();await Render(w,"landing");
        var dialog=new MachineDialog(l,null);Prepare(dialog);dialog.Show();
        await Render(dialog,"create");
        var preset=Control<ComboBox>(dialog,"Preset");
        var source=Control<ComboBox>(dialog,"SourceChoice");
        source.SelectedIndex=1;preset.SelectedIndex=3;
        Ensure(Control<TextBox>(dialog,"MemoryInput").Text=="4096","desktop preset");
        Ensure((int)Control<ComboBox>(dialog,"VideoInput").SelectedValue==512,"desktop graphics setting");
        Control<ComboBox>(dialog,"GraphicsInput").SelectedIndex=1;
        Ensure(Control<ComboBox>(dialog,"VideoInput").Items.Count==3,"VGA limit enforced in interface");
        Control<ComboBox>(dialog,"GraphicsInput").SelectedIndex=0;
        Ensure(Control<ComboBox>(dialog,"VideoInput").Items.Count==6,"six QXL allocation tiers");
        await Render(dialog,"custom-iso");
        preset.SelectedIndex=2;
        Ensure(Control<TextBox>(dialog,"MemoryInput").Text=="2048","laptop preset");
        Control<TextBox>(dialog,"MemoryInput").Text="257";Click(dialog,"SaveBtn");
        Ensure(Control<TextBlock>(dialog,"ErrorText").Text.Length>0,"invalid entry flagged inline");
        dialog.Close();
        if(offline){w.Close();return;}
        Ensure(!l.List().Any(),"test library starts empty");
        var m=await l.Create("Alpine Linux",new Settings(1,384,128,1),true);
        Click(w,"TrashBtn");Click(w,"TrashBtn");
        Ensure(Control<TextBlock>(w,"TitleText").Text==m.Name,"machine in Windows library");
        Click(w,"RunBtn");
        await Until(()=>l.ReadTail(m,false).Contains("SV ROOT label"),105,"No lab root. "+Control<TextBlock>(w,"NoticeText").Text);
        Ensure(l.IsLocked(m.Id),"VM protected while running");
        await Reject(()=>l.Snapshot(m,"running"),"live disk clone");
        await Task.Delay(1300);
        Ensure(Control<Image>(w,"ScreenImage").Source is WriteableBitmap bitmap&&bitmap.PixelWidth>=640,"live WPF framebuffer");
        await Render(w,"console");
        var priorState=w.WindowState;
        Click(w,"FullBtn");
        Ensure(w.WindowStyle==WindowStyle.None && w.WindowState==WindowState.Maximized &&
            Control<FrameworkElement>(w,"Sidebar").Visibility==Visibility.Collapsed,"fullscreen console");
        Click(w,"FullBtn");
        Ensure(w.WindowState==priorState && w.WindowStyle==WindowStyle.SingleBorderWindow &&
            Control<FrameworkElement>(w,"Sidebar").Visibility==Visibility.Visible,"exit fullscreen");
        Click(w,"PauseBtn");
        await Until(()=>Control<TextBlock>(w,"StateText").Text=="Paused",8,"Pause");
        await Task.Delay(440);
        Click(w,"CaptureBtn");
        await Until(()=>File.Exists(l.Preview(m))&&Control<Button>(w,"PauseBtn").IsEnabled,10,"Preview save");
        await Task.Delay(320);
        CompareDisplay(w,l.Preview(m));
        Click(w,"PauseBtn");
        await Until(()=>Control<TextBlock>(w,"StateText").Text=="Running",8,"Resume");
        Report("PASS  pause and resume");
        Control<RadioButton>(w,"ActivityTab").IsChecked=true;
        var details=Control<Panel>(w,"Details").Children.OfType<StackPanel>().ToArray();
        Ensure(details.Length==6 && details.All(box=>((TextBlock)box.Children[1]).Text!="—"),"live metrics on tab change");
        await Render(w,"telemetry");
        Control<RadioButton>(w,"OverviewTab").IsChecked=true;
        await Render(w,"live");
        Click(w,"RunBtn");
        await Until(()=>!l.IsLocked(m.Id)&&Control<TextBlock>(w,"StateText").Text=="Powered off",45,"Shutdown");
        Ensure(l.ReadTail(m,false).Contains("SV SYNC"),"guest completed shutdown");
        Ensure(l.ReadHistory(m)?.Samples.Length>1,"telemetry persistence");
        Control<RadioButton>(w,"SnapTab").IsChecked=true;
        Control<TextBox>(w,"SnapshotName").Text="Clean install";
        Click(w,"SnapBtn");
        await Until(()=>l.Read(m.Id).Snapshots.Length==1&&Control<Button>(w,"SnapBtn").IsEnabled,25,"Snapshot");
        await Render(w,"snapshots");
        Control<RadioButton>(w,"OverviewTab").IsChecked=true;
        await Render(w,"overview");
        w.Close();
        l.Move(l.Read(m.Id),true);
        Ensure(!l.List().Any(),"test VM retired");
    }
}
