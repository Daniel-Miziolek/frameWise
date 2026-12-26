using System.Windows;
using System.Windows.Interop;
using FrameWise.Core;
using Microsoft.Web.WebView2.Core;

namespace FrameWise;

public partial class MainWindow : Window
{
    private const string Host = "app.framewise";
    private readonly Engine _engine = new();
    private Bridge? _bridge;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            var dark = 1;
            var caption = 0x001E1815;
            Native.DwmSetWindowAttribute(handle, 20, ref dark, 4);
            Native.DwmSetWindowAttribute(handle, 35, ref caption, 4);
        };
        Loaded += async (_, _) => await InitializeAsync();
        Closed += (_, _) =>
        {
            _bridge?.Dispose();
            _engine.Dispose();
        };
    }

    private async Task InitializeAsync()
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Paths.Data, "webview"));
            await View.EnsureCoreWebView2Async(environment);
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException)
        {
            Log.Error("WebView2", ex);
            MessageBox.Show("Could not start the Microsoft Edge WebView2 component. Install it from Microsoft's website and try again.", "FrameWise", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
            return;
        }
        var core = View.CoreWebView2;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
        core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith($"https://{Host}/", StringComparison.Ordinal);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        _bridge = new Bridge(_engine, core, Dispatcher, $"https://{Host}/");
        core.Navigate($"https://{Host}/index.html");
        _engine.Start();
    }
}
