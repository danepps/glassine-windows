using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Glassine.Viewer;
using Microsoft.UI.Xaml;

namespace Glassine.App;

public partial class App : Application
{
    private readonly DocumentOpener opener;
    private readonly Opening? first;
    private readonly SettingsStore settings;
    private Window? window;

    /// <param name="first">The document named on the command line, already being opened.</param>
    internal App(DocumentOpener opener, Opening? first, SettingsStore settings)
    {
        this.opener = opener;
        this.settings = settings;
        this.first = first;
        ErrorLog.Watch(this);
        InitializeComponent();
        LaunchTimeline.Mark("app");
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (Probe.BareWindow)
        {
            window = new Window { Title = "Glassine" };
            LaunchTimeline.MarkFirstFrame(thenWrite: true);
            window.Activate();
            return;
        }
        var main = new MainWindow(opener, settings);
        window = main;
        LaunchTimeline.Mark("window");
        LaunchTimeline.MarkFirstFrame(thenWrite: first is null);
        main.Activate();
        LaunchTimeline.Mark("activated");
        if (first is not null) main.Show(first);
    }
}
