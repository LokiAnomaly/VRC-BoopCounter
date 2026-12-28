using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace BoopCounter.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Program.EnableUiLog(action => Dispatcher.UIThread.Post(action));
        Dispatcher.UIThread.UnhandledException += (_, args) =>
        {
            if (Program.SmokeTest)
            {
                Console.Error.WriteLine(args.Exception);
                Environment.Exit(1);
            }

            NativeMethods.ShowError(args.Exception.Message);
            args.Handled = true;
        };

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();

        base.OnFrameworkInitializationCompleted();
    }
}
