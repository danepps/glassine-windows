using Glassine.App.Diagnostics;
using Glassine.App.Services;
using Microsoft.UI.Xaml;

namespace Glassine.App;

public partial class App : Application
{
    private readonly AppServices services;
    private Opening? first;
    private readonly string[] files;
    private Window? window;

    /// <param name="first">The first of the files, already being opened.</param>
    /// <param name="files">What the app was launched with.</param>
    internal App(AppServices services, Opening? first, string[] files)
    {
        (this.services, this.first, this.files) = (services, first, files);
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
        var main = new MainWindow(services);
        window = main;
        LaunchTimeline.Mark("window");
        LaunchTimeline.MarkFirstFrame(thenWrite: first is null);
        main.Appear();
        LaunchTimeline.Mark("activated");
        foreach (string file in files) main.Open(file, file == files[0] ? first : null);
        first = null; // the document is its tab's now, to be let go with it
        if (files.Length == 0) main.AddTab();
        main.Closed += (_, _) => SingleInstance.Leave();
        SingleInstance.Listen(() => main.DispatcherQueue.TryEnqueue(main.ReceiveFiles));
    }
}
