using System.Windows;

namespace SandVisor.Desktop;

public partial class App : Application {
    protected override void OnStartup(StartupEventArgs e) {
        base.OnStartup(e);
        try {
            var lib=new Library();
            MainWindow=new MainWindow(lib);
            MainWindow.Show();
        } catch(Exception error){
            MessageBox.Show(error.Message,"SandVisor",MessageBoxButton.OK,MessageBoxImage.Error);
            Shutdown(1);
        }
    }
}
