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
/// <param name="Stop">Owned by the tab, which can cancel the work even before the file has been read.</param>
internal sealed record Opening(string Path, MarkdownLook Look, Task<ViewerDocument> Document, CancellationTokenSource Stop)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>What a file said when it was read again.</summary>
/// <param name="Document">Null when it says what it did.</param>
/// <param name="Stamp">The version that was read.</param>
internal sealed record Reopened(ViewerDocument? Document, FileStamp Stamp);

/// <summary>Opens files for the viewer, typesetting Markdown into a PDF first. Works off the interface's thread.</summary>
internal sealed class DocumentOpener : IAsyncDisposable
{
    /// <summary>The kinds of file the picker offers.</summary>
    public static IReadOnlyList<string> Extensions => LinkPolicy.DocumentExtensions;

    // Made on first use: a PDF needs no browser.
    private readonly Lazy<MarkdownTypesetter> typesetter = new(() => new MarkdownTypesetter());

    /// <param name="password">For a PDF that has asked for one.</param>
    public Opening Start(string path, MarkdownLook look, string? password = null)
    {
        var stop = new CancellationTokenSource();
        var cancellation = stop.Token;
        return new(path, look, Task.Run(() => OpenAsync(path, look, password, cancellation), cancellation), stop);
    }

    private async Task<ViewerDocument> OpenAsync(string path, MarkdownLook look, string? password, CancellationToken cancellation)
    {
        string name = Path.GetFileName(path);
        ViewerDocument document;
        if (LinkPolicy.IsMarkdown(path))
        {
            var stamp = FileStamp.Of(path); // before it is read
            var text = await File.ReadAllTextAsync(path, cancellation).ConfigureAwait(false);
            document = (await TypesetAsync(path, name, look, text, stamp, cancellation).ConfigureAwait(false))!;
        }
        else document = OpenPdf(path, name, password);
        LaunchTimeline.Mark("opened");
        return document;
    }

    /// <summary>Reads the file of an open document again, which another program has written.</summary>
    /// <param name="mayBeEmpty">Whether to take an empty Markdown file for a finished one.</param>
    /// <exception cref="IOException">It is empty, or see <see cref="FileStamp.Read"/>.</exception>
    /// <exception cref="PdfException"/>
    /// <exception cref="TypesetException"/>
    public Task<Reopened> ReopenAsync(ViewerDocument shown, MarkdownLook look, bool mayBeEmpty, CancellationToken cancellation = default) => Task.Run(async () =>
    {
        string path = shown.Path!;
        var (bytes, stamp) = FileStamp.Read(path);
        cancellation.ThrowIfCancellationRequested();
        ViewerDocument? document = null;
        if (shown.File is { } file)
        {
            if (!file.Holds(shown, bytes)) document = new(shown.Pdf.OpenAgain(bytes), shown.Name, file: new(path, stamp));
        }
        else
        {
            using var reader = new StreamReader(new MemoryStream(bytes));
            string text = await reader.ReadToEndAsync(cancellation).ConfigureAwait(false);
            if (!mayBeEmpty && string.IsNullOrWhiteSpace(text)) throw new IOException("The file is empty.");
            document = await TypesetAsync(path, shown.Name, look, text, stamp, cancellation, shown.TypesetFrom).ConfigureAwait(false);
        }
        _ = document?.Outline; // read here, and not on the interface's thread
        return new Reopened(document, stamp);
    }, cancellation);

    private static ViewerDocument OpenPdf(string path, string name, string? password)
    {
        var stamp = FileStamp.Of(path); // before it is read
        return new(PdfDocument.Open(path, password), name, file: new(path, stamp));
    }

    /// <param name="known">The page there is already, as a hash.</param>
    /// <returns>Null when the text gives the page there is already, pictures and all.</returns>
    private async Task<ViewerDocument?> TypesetAsync(string path, string name, MarkdownLook look, string text, FileStamp? stamp,
        CancellationToken cancellation, string? known = null)
    {
        var (style, options) = Setting(path, look);
        cancellation.ThrowIfCancellationRequested();
        var rendered = MarkdownRenderer.Render(text, style);
        cancellation.ThrowIfCancellationRequested();
        if (known is not null && rendered.HashOfHtml() == known) return null;
        // The tab orders requests before reading the file. Arrival at the typesetter can be in the opposite order.
        var set = await typesetter.Value.TypesetAsync(rendered, options, cancellation).ConfigureAwait(false);
        cancellation.ThrowIfCancellationRequested();
        var pdf = PdfDocument.Open(set.Pdf);
        try
        {
            var sizes = pdf.ReadPageSizes();
            var outline = set.Outline.Select(entry =>
                new OutlineRow(entry.Level, entry.Text, entry.PageIndex, Math.Max(0, sizes[entry.PageIndex].Height - entry.Y))).ToList();
            return new(pdf, name, outline, path: path, stamp: stamp, page: set.HashOfHtml,
                source: new(look, set.Problem, set.Layout == MarkdownLayout.Continuous ? rendered : null), pageSizes: sizes);
        }
        catch
        {
            pdf.Dispose();
            throw;
        }
    }

    private static (MarkdownOptions Style, TypesetOptions Options) Setting(string path, MarkdownLook look)
    {
        var layout = look.IsContinuous ? MarkdownLayout.Continuous : MarkdownLayout.Pages;
        string? folder = Path.GetDirectoryName(path);
        return (new()
        {
            Title = Path.GetFileNameWithoutExtension(path), StyleId = look.Style, BodySize = look.Size, Layout = layout, BaseDirectory = folder, Output = MarkdownOutput.Reader,
        }, new() { BaseDirectory = folder, Layout = layout });
    }

    /// <summary>
    /// What is to leave the app, for a file or a printer: the PDF that is shown, always in pages. As on
    /// the Mac it is made from what is on screen, and the file is not read again.
    /// </summary>
    /// <exception cref="PdfException"/>
    /// <exception cref="TypesetException"/>
    public Task<byte[]> ForOutputAsync(ViewerDocument shown, bool forPrinting = false) => Task.Run(async () =>
    {
        if (!shown.NeedsPages)
        {
            TypesetResult.CheckOutput(shown.Source?.Problem, forPrinting);
            return shown.Highlights.Current();
        }
        var source = shown.Source!;
        var (style, options) = Setting(shown.Path!, source.Look with { IsContinuous = false });
        MarkdownResult pages;
        try
        {
            pages = MarkdownRenderer.InPages(source.Continuous!, style);
        }
        catch (MarkdownRenderException error)
        {
            throw new TypesetException(TypesetFailure.LoadFailed, error.Message, error);
        }
        var set = await typesetter.Value.TypesetAsync(pages, options).ConfigureAwait(false);
        TypesetResult.CheckOutput(set.Problem, forPrinting);
        return set.Pdf;
    });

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
        TypesetException { Reason: TypesetFailure.IncompleteOutput } => "Glassine could not finish the PDF's bookmarks and links. Reopen the document and try again.",
        TypesetException => "The Markdown could not be typeset.",
        FileNotFoundException or DirectoryNotFoundException => "The file is not there.",
        UnauthorizedAccessException => "Windows did not allow it.",
        _ => error.Message,
    };

    public ValueTask DisposeAsync() => typesetter.IsValueCreated ? typesetter.Value.DisposeAsync() : ValueTask.CompletedTask;
}
