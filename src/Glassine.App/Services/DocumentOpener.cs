using Glassine.App.Diagnostics;
using Glassine.Core;
using Glassine.Markdown;
using Glassine.Pdf;
using Glassine.Typeset;
using Glassine.Viewer;

namespace Glassine.App.Services;

/// <summary>A document being opened.</summary>
/// <param name="Path">The file's full path.</param>
/// <param name="Look">How it is typeset, if it is Markdown.</param>
internal sealed record Opening(string Path, MarkdownLook Look, Task<ViewerDocument> Document)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>Opens files for the viewer, typesetting Markdown into a PDF first. Works off the interface's thread.</summary>
internal sealed class DocumentOpener : IAsyncDisposable
{
    /// <summary>The kinds of file the picker offers.</summary>
    public static string[] Extensions { get; } = [".pdf", ".md", ".markdown"];

    // Made on first use: a PDF needs no browser.
    private readonly Lazy<MarkdownTypesetter> typesetter = new(() => new MarkdownTypesetter());

    /// <param name="password">For a PDF that has asked for one.</param>
    public Opening Start(string path, MarkdownLook look, string? password = null) => new(path, look, Task.Run(() => OpenAsync(path, look, password)));

    private async Task<ViewerDocument> OpenAsync(string path, MarkdownLook look, string? password)
    {
        string name = Path.GetFileName(path);
        var document = LinkPolicy.IsMarkdown(path) ? await TypesetAsync(path, name, look).ConfigureAwait(false) : OpenPdf(path, name, password);
        LaunchTimeline.Mark("opened");
        return document;
    }

    private static ViewerDocument OpenPdf(string path, string name, string? password)
    {
        var stamp = FileStamp.Of(path); // before it is read
        return new(PdfDocument.Open(path, password), name, file: new(path, stamp));
    }

    private async Task<ViewerDocument> TypesetAsync(string path, string name, MarkdownLook look)
    {
        var layout = look.IsContinuous ? MarkdownLayout.Continuous : MarkdownLayout.Pages;
        string text = await File.ReadAllTextAsync(path).ConfigureAwait(false);
        var set = await typesetter.Value.TypesetAsync(text,
            new MarkdownOptions { Title = Path.GetFileNameWithoutExtension(path), StyleId = look.Style, BodySize = look.Size, Layout = layout },
            // By name, so that another look chosen meanwhile ends this one.
            new TypesetOptions { BaseDirectory = Path.GetDirectoryName(path), Layout = layout, DocumentId = path }).ConfigureAwait(false);
        var pdf = PdfDocument.Open(set.Pdf);
        var sizes = pdf.ReadPageSizes();
        return new(pdf, name, set.Outline.Select(entry =>
            new OutlineRow(entry.Level, entry.Text, entry.PageIndex, Math.Max(0, sizes[entry.PageIndex].Height - entry.Y))).ToList(), path: path);
    }

    /// <summary>What goes wrong with files and PDFs, and not with this program.</summary>
    public static bool IsExpected(Exception error) => error is PdfException or IOException or UnauthorizedAccessException;

    /// <summary>Why a file could not be saved, as a sentence for the reader.</summary>
    public static string SaveReason(Exception error) => error switch
    {
        PdfException => error.Message,
        UnauthorizedAccessException => "The file is read-only, or you are not allowed to change it.",
        DirectoryNotFoundException => "Its folder is not there.",
        IOException { HResult: unchecked((int)0x80070020) or unchecked((int)0x80070021) } => "Another program is using it.",
        IOException { HResult: unchecked((int)0x80070070) or unchecked((int)0x80070027) } => "The disk is full.",
        _ => "The disk could not be written.",
    };

    /// <summary>Why a file could not be opened, as a sentence for the reader.</summary>
    public static string Reason(Exception error) => error switch
    {
        PdfDamagedException => "The file is damaged.",
        NotAPdfException => "It is not a PDF.",
        PdfUnsupportedSecurityException => "It is protected in a way Glassine does not support.",
        TypesetException { Reason: TypesetFailure.RuntimeMissing } => "Markdown needs the Microsoft Edge WebView2 Runtime, which is not installed.",
        TypesetException => "The Markdown could not be typeset.",
        FileNotFoundException or DirectoryNotFoundException => "The file is not there.",
        UnauthorizedAccessException => "Windows did not allow it.",
        _ => error.Message,
    };

    public ValueTask DisposeAsync() => typesetter.IsValueCreated ? typesetter.Value.DisposeAsync() : ValueTask.CompletedTask;
}
