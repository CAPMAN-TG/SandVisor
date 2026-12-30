using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SandVisor.Desktop;

public partial class MainWindow {
    private WriteableBitmap? frame;
    private long displayed=-1;
    private readonly HashSet<uint> held=[];
    private WindowState previousState;
    private ResizeMode previousMode;
    private Thickness previousMargin;
    private GridLength previousRail;
    private Rect previousBounds;
    private byte buttons;
    private int lastX,lastY;
    private string requested="";
    private RemoteDisplay? View=>active?session!.Display:null;
    private void ShowFrame(){
        ScreenImage.Source=null;Preview.Source=null;
        StoppedConsole.Visibility=Vis(!active);
        NoPreview.Visibility=Vis(!active);
        if(vm==null)return;
        if(active){
            PreviewMeta.Text="Live";
            if(frame!=null){ScreenImage.Source=frame;Preview.Source=frame;}
            Paint(null,EventArgs.Empty);
            return;
        }
        requested="";
        PreviewMeta.Text="Offline";FrameLabel.Text="No saved frame";ScreenSize.Text="Disconnected";
        DisplayMessage.Text=trash?"Recover to view the display":"Start to see the guest display";
        if(trash)return;
        try{
            var path=lib.Preview(vm);
            var info=new FileInfo(path);
            if(!info.Exists || info.Length>64*1024*1024)return;
            using var stream=File.OpenRead(path);
            var image=new BitmapImage();image.BeginInit();
            image.StreamSource=stream;image.CacheOption=BitmapCacheOption.OnLoad;image.DecodePixelWidth=880;
            image.EndInit();image.Freeze();
            Preview.Source=image;
            NoPreview.Visibility=Visibility.Collapsed;
            PreviewMeta.Text="Saved frame";FrameLabel.Text=info.LastWriteTime.ToString("g");
        }catch(Exception ex)when(ex is IOException or FormatException or NotSupportedException or UnauthorizedAccessException){
            DisplayMessage.Text="No readable display capture";
        }
    }
    private void Paint(object? sender,EventArgs e){
        var r=View;
        if(r==null||WindowState==WindowState.Minimized||r.Version==displayed)return;
        r.Present(frame==null?-1:displayed,(w,h,bytes,v,area)=>{
            if(w==0||h==0||v==displayed)return;
            if(frame==null||frame.PixelWidth!=w||frame.PixelHeight!=h){
                frame=new WriteableBitmap(w,h,96,96,PixelFormats.Bgr32,null);
                Preview.Source=frame;ScreenImage.Source=frame;
            }
            var region=new Int32Rect(area.X,area.Y,area.Width,area.Height);
            frame.WritePixels(region,bytes,checked(4*w),area.X,area.Y);
            displayed=v;
            FrameLabel.Text=$"{w} × {h}";
            UpdateSizeLabel();
        });
    }
    private void UpdateSizeLabel(){
        if(View is not {} r)return;
        string mode=$"{r.Width} × {r.Height}";
        if(requested==mode)requested="";
        ScreenSize.Text=mode+(requested==""?"  ·  "+(FitItem.IsChecked?"Fit window":"Native size"):"  ·  Requested "+requested);
    }
    private async void CapturePreview(object sender,RoutedEventArgs e){
        if(!active||session is not {} s)return;
        await Operate("Saving frame…",async ()=>{
            await lib.SavePreview(s);Note("Saved a display capture in this machine’s disk folder.");
        });
        Screen.Focus();
    }
    private void ConsoleButton(object sender,RoutedEventArgs e){if(!trash)ConsoleTab.IsChecked=true;}
    private void OpenConsole(object sender,MouseButtonEventArgs e){if(!trash)ConsoleTab.IsChecked=true;}
    private void SizeMenu(object sender,RoutedEventArgs e)=>Popup(SizeBtn);
    private void FitScreen(object sender,RoutedEventArgs e){
        ScreenImage.Stretch=FitItem.IsChecked?Stretch.Uniform:Stretch.None;
        UpdateSizeLabel();Screen.Focus();
    }
    private void RequestSize(object sender,RoutedEventArgs e){
        if(View is not {} r)return;
        var values=((string)((MenuItem)sender).Tag).Split(' ').Select(int.Parse).ToArray();
        try{
            r.Resize(values[0],values[1]);
            requested=$"{values[0]} × {values[1]}";UpdateSizeLabel();
            InputHint.Text="The guest driver decides whether to change mode.";
            Screen.Focus();
        }catch(Exception error){Note(error.Message);}
    }
    private async void SendCad(object sender,RoutedEventArgs e){
        if(session is {} s && active && !paused){
            ReleaseInput();
            await Operate("Sending keys…",()=>s.SendKey("ctrl","alt","delete"));
            Screen.Focus();
        }
    }
    private void ToggleFull(object sender,RoutedEventArgs e){if(active)ChangeFull(!fullscreen);}
    private void ChangeFull(bool value){
        if(fullscreen==value)return;
        fullscreen=value;
        if(value){
            previousState=WindowState;previousMargin=WorkArea.Margin;
            previousMode=ResizeMode;previousRail=Shell.ColumnDefinitions[0].Width;
            previousBounds=RestoreBounds;
            WindowState=WindowState.Normal;
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
            Shell.ColumnDefinitions[0].Width=new GridLength(0);
            WorkArea.Margin=new Thickness(0);
            Sidebar.Visibility=Tabs.Visibility=Header.Visibility=ConsoleBar.Visibility=NoticeBox.Visibility=Visibility.Collapsed;
            WindowState=WindowState.Maximized;
            Screen.CornerRadius=new CornerRadius(0);
            ScreenImage.Stretch=Stretch.Uniform;
            Screen.Focus();
        }else{
            WindowState=WindowState.Normal;
            ResizeMode=previousMode;WindowStyle=WindowStyle.SingleBorderWindow;
            if(!previousBounds.IsEmpty){
                Width=previousBounds.Width;Height=previousBounds.Height;
                Left=previousBounds.X;Top=previousBounds.Y;
            }
            WindowState=previousState;
            Shell.ColumnDefinitions[0].Width=previousRail;WorkArea.Margin=previousMargin;
            Sidebar.Visibility=Tabs.Visibility=Header.Visibility=ConsoleBar.Visibility=Visibility.Visible;
            NoticeBox.Visibility=Vis(NoticeText.Text.Length>0);
            Screen.CornerRadius=new CornerRadius(8);
            ScreenImage.Stretch=FitItem.IsChecked?Stretch.Uniform:Stretch.None;
            Screen.Focus();
        }
    }

    private void ReleaseInput(){
        if(session?.Display is {} r){
            TryInput(()=>{
                foreach(var key in held)r.Key(key,false);
                if(buttons!=0)r.Mouse(lastX,lastY,0);
            });
        }
        held.Clear();buttons=0;
        if(Screen?.IsMouseCaptured==true)Screen.ReleaseMouseCapture();
    }
    private void DeactivateView(object? sender,EventArgs e)=>ReleaseInput();
    private void LeaveScreen(object sender,KeyboardFocusChangedEventArgs e)=>ReleaseInput();
    private void TryInput(Action send){
        try{send();}
        catch(Exception ex)when(ex is IOException or System.Net.Sockets.SocketException or ObjectDisposedException){
            if(session is {Running:true}&&!powerRequested)Note("Guest input unavailable. "+ex.Message);
        }
    }
    private void PointerMove(object sender,MouseEventArgs e){
        if(!active||paused||frame==null||!Screen.IsKeyboardFocused)return;
        Move(e,0);
    }
    private void PointerDown(object sender,MouseButtonEventArgs e){
        if(!active||paused)return;
        Screen.Focus();Screen.CaptureMouse();
        buttons|=Mask(e.ChangedButton);Move(e,0);e.Handled=true;
    }
    private static byte Mask(MouseButton b)=>b switch {MouseButton.Left=>1,MouseButton.Middle=>2,MouseButton.Right=>4,_=>0};
    private void PointerUp(object sender,MouseButtonEventArgs e){
        buttons=(byte)(buttons & ~Mask(e.ChangedButton));Move(e,0);
        if(buttons==0)Screen.ReleaseMouseCapture();
        e.Handled=true;
    }
    private void PointerWheel(object sender,MouseWheelEventArgs e){
        if(!Screen.IsKeyboardFocused)return;
        Move(e,(byte)(e.Delta>0?8:16));Move(e,0);e.Handled=true;
    }
    private void Move(MouseEventArgs e,byte wheel){
        if(View is not {} r || frame==null||paused)return;
        var p=e.GetPosition(Screen);
        double w=Screen.ActualWidth,h=Screen.ActualHeight;
        double scale=ScreenImage.Stretch==Stretch.None?1:Math.Min(w/frame.PixelWidth,h/frame.PixelHeight);
        if(scale<=0)return;
        lastX=(int)((p.X-(w-frame.PixelWidth*scale)/2)/scale);
        lastY=(int)((p.Y-(h-frame.PixelHeight*scale)/2)/scale);
        TryInput(()=>r.Mouse(lastX,lastY,(byte)(buttons|wheel)));
    }
    private void KeyDownView(object sender,KeyEventArgs e){
        Key key=e.Key==Key.System?e.SystemKey:e.Key;
        if(key==Key.F11&&active&&ConsolePanel.IsVisible){
            if(!e.IsRepeat)ChangeFull(!fullscreen);
            e.Handled=true;return;
        }
        if(!Screen.IsKeyboardFocused||!ConsolePanel.IsVisible){
            if(key==Key.F5&&!busy){Reload(sender,e);e.Handled=true;}
            if(key==Key.N&&Keyboard.Modifiers==ModifierKeys.Control&&!busy){NewMachine(sender,e);e.Handled=true;}
            return;
        }
        if(key==Key.RightCtrl){
            ReleaseInput();
            if(fullscreen)ChangeFull(false);
            ConsoleTab.Focus();
            e.Handled=true;return;
        }
        if(paused||View is not {} r)return;
        uint sym=Symbol(key);
        if(sym!=0){held.Add(sym);TryInput(()=>r.Key(sym,true));}
        e.Handled=true;
    }
    private void KeyUpView(object sender,KeyEventArgs e){
        Key key=e.Key==Key.System?e.SystemKey:e.Key;
        uint sym=Symbol(key);
        if(View is {} r && sym!=0 && held.Remove(sym)){
            TryInput(()=>r.Key(sym,false));e.Handled=true;
        }
    }
    // RFB uses X11 key symbols. Shift is sent as a separate physical modifier.
    private static uint Symbol(Key key){
        if(key>=Key.A&&key<=Key.Z)return (uint)('a'+(key-Key.A));
        if(key>=Key.D0&&key<=Key.D9)return (uint)('0'+(key-Key.D0));
        if(key>=Key.NumPad0&&key<=Key.NumPad9)return (uint)(0xffb0+(key-Key.NumPad0));
        if(key>=Key.F1&&key<=Key.F12)return (uint)(0xffbe+(key-Key.F1));
        return key switch {
            Key.Enter=>0xff0d,Key.Back=>0xff08,Key.Tab=>0xff09,Key.Escape=>0xff1b,Key.Space=>32,
            Key.Left=>0xff51,Key.Right=>0xff53,Key.Up=>0xff52,Key.Down=>0xff54,Key.Home=>0xff50,Key.End=>0xff57,
            Key.Delete=>0xffff,Key.Insert=>0xff63,Key.PageUp=>0xff55,Key.PageDown=>0xff56,
            Key.LeftShift=>0xffe1,Key.RightShift=>0xffe2,Key.LeftCtrl=>0xffe3,Key.LeftAlt=>0xffe9,Key.RightAlt=>0xffea,
            Key.LWin=>0xffeb,Key.RWin=>0xffec,Key.CapsLock=>0xffe5,Key.NumLock=>0xff7f,Key.Scroll=>0xff14,
            Key.OemPlus=>'=',Key.OemMinus=>'-',Key.OemComma=>',',Key.OemPeriod=>'.',Key.Oem1=>';',
            Key.Oem2=>'/',Key.Oem3=>96,Key.Oem4=>'[',Key.Oem5=>'\\',Key.Oem6=>']',Key.Oem7=>'\'',Key.Oem102=>'\\',
            Key.Add=>0xffab,Key.Subtract=>0xffad,Key.Multiply=>0xffaa,Key.Divide=>0xffaf,Key.Decimal=>0xffae,
            _=>0
        };
    }
}
