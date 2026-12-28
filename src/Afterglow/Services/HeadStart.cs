using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Afterglow.Services;

/// <summary>
/// Loads what the app is about to need on other processor cores while the main thread starts up. Every part has to be
/// unpacked from the one large file, and one after the other that took seconds. Nothing depends on this: whatever is
/// not there in time is loaded as usual.
/// </summary>
static class HeadStart
{
    // In the order in which they are needed, large ones first where that makes no difference.
    static readonly string[] Parts =
    [
        "System.Windows.Forms", "Microsoft.Windows.SDK.NET", "System.Private.Xml", "PresentationFramework.Aero2", "System.Text.Json", "System.Net.Http", "WinRT.Runtime", "System.Windows.Forms.Primitives", "System.Private.Windows.Core",
        "System.ComponentModel.TypeConverter", "NAudio.Wasapi", "System.Net.Primitives", "System.Text.Encodings.Web", "System.Security.Cryptography", "System.Drawing.Common", "System.Private.Windows.GdiPlus", "UIAutomationTypes",
        "Emoji.Wpf", "Typography.OpenFont", "Typography.GlyphLayout", "System.Text.RegularExpressions", "System.Net.Sockets", "System.Net.Requests", "System.Windows.Controls.Ribbon", "WindowsFormsIntegration", "UIAutomationProvider",
        "System.Configuration.ConfigurationManager", "PresentationFramework-SystemXml", "System.IO.Compression", "NAudio.Core", "System.Linq", "System.Collections.Concurrent",
    ];

    static int _begun;

    public static void Begin()
    {
        if (Interlocked.Exchange(ref _begun, 1) != 0) return;
        int next = -1;
        for (int i = 0; i < Math.Clamp(Environment.ProcessorCount - 2, 1, 5); i++)
            new Thread(() =>
            {
                while (Interlocked.Increment(ref next) is var n && n < Parts.Length)
                    try { Assembly.Load(Parts[n]); } catch { }
            }) { IsBackground = true, Name = "Head start" }.Start();
        // The look of buttons and the fonts are shared by all threads once they have been read.
        var look = new Thread(() =>
        {
            try
            {
                var some = new StackPanel { Children = { new Button { Content = "A" }, new Slider(), new TextBlock { Text = "A", FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI") }, new Image(), new ToolTip() } };
                some.Measure(new Size(300, 300));
                some.Arrange(new Rect(0, 0, 300, 300));
            }
            catch { }
            System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
        }) { IsBackground = true, Name = "Head start, look" };
        look.SetApartmentState(ApartmentState.STA);
        look.Start();
    }
}
