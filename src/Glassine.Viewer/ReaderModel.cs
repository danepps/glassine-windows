using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Glassine.Core;

namespace Glassine.Viewer;

/// <summary>What the window's words and lists say. The window binds to it and holds no rules of its own.</summary>
public sealed class ReaderModel : INotifyPropertyChanged
{
    public const string AppName = "Glassine";

    private ViewerDocument? document;
    private int page;
    private double zoom = 1;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string WindowTitle => document is null ? AppName : $"{document.Name} \u2013 {AppName}";

    /// <summary>"Page 2 of 20", or nothing without a document.</summary>
    public string Readout => document is null ? "" : document.Readout(page);

    public string ZoomText => document is null ? "" : zoom.ToString("P0", CultureInfo.CurrentCulture);

    /// <summary>What the window says in place of a page: that it is opening something, or why it could not.</summary>
    public string Message { get; private set => Set(ref field, value); } = "";

    public IReadOnlyList<OutlineRow> Outline { get; private set => Set(ref field, value); } = [];

    public bool IsSidebarOpen { get; set => Set(ref field, value); }

    /// <summary>The dark paper pages are shown on, or null for their own colours.</summary>
    public DarkPaper? Paper { get; set => Set(ref field, value); }

    public void Opening(string name) => Message = $"Opening {name}\u2026";

    /// <summary>Shows a document, from its first page. The sidebar opens for one with an outline.</summary>
    public void Show(ViewerDocument shown)
    {
        document = shown;
        page = 0;
        Message = "";
        Changed(nameof(WindowTitle));
        Changed(nameof(Readout));
        Changed(nameof(ZoomText));
        Outline = [];
    }

    /// <summary>Fills in the sidebar, which can be later than the first page.</summary>
    public void ShowOutline(ViewerDocument from, IReadOnlyList<OutlineRow> rows)
    {
        if (from != document) return;
        Outline = rows;
        IsSidebarOpen = rows.Count > 0;
    }

    public void Failed(string name, string reason) => Message = $"{name} could not be opened. {reason}";

    public void PageChanged(int current)
    {
        if (current == page) return;
        page = current;
        Changed(nameof(Readout));
    }

    public void ZoomChanged(double current)
    {
        zoom = current;
        Changed(nameof(ZoomText));
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        Changed(name);
    }

    private void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
}
