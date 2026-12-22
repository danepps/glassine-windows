using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Glassine.Pdf;

/// <summary>An open PDFium document with everything that must be closed before it.</summary>
/// <remarks>
/// All members but <see cref="Open"/> are for callers that hold the gate, as is
/// true of every raw handle they return. Closing takes the gate too, on
/// whichever thread it happens: a document that was never disposed is closed by
/// the finalizer thread, which waits for the call in progress.
/// </remarks>
internal sealed unsafe class DocumentHandle : SafeHandle
{
    /// <summary>Parsed pages kept open: the ones on screen and their neighbours.</summary>
    private const int OpenPages = 12;

    private GCHandle pin;
    private readonly List<(int Index, nint Page)> pages = [];
    private nint form;
    private nint* formInfo;
    private bool formTried;

    private DocumentHandle(byte[] bytes, string? password) : base(0, ownsHandle: true)
    {
        Bytes = bytes;
        Password = password;
        // PDFium reads from this array for as long as the document is open.
        pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
    }

    /// <summary>The file as opened.</summary>
    public byte[] Bytes { get; }

    /// <summary>What it was opened with.</summary>
    public string? Password { get; }

    public override bool IsInvalid => handle == 0;

    public static DocumentHandle Open(byte[] bytes, string? password)
    {
        var document = new DocumentHandle(bytes, password);
        uint error;
        using (Pdfium.Enter())
        {
            var secret = password is null ? null : Encoding.UTF8.GetBytes(password + "\0");
            fixed (byte* p = secret)
                document.SetHandle(NativeMethods.FPDF_LoadMemDocument64((byte*)document.pin.AddrOfPinnedObject(), (nuint)bytes.Length, p));
            if (!document.IsInvalid && NativeMethods.FPDF_GetPageCount(document.handle) > 0) return document;
            error = document.IsInvalid ? (uint)NativeMethods.FPDF_GetLastError().Value : 0;
        }
        if (document.IsInvalid) document.pin.Free();
        document.Dispose();
        throw error switch
        {
            4 => new PdfPasswordException(password is not null),
            5 => new PdfUnsupportedSecurityException(),
            // The header may follow some other bytes, but only within the first kilobyte.
            _ => bytes.AsSpan(0, Math.Min(bytes.Length, 1024)).IndexOf("%PDF-"u8) < 0
                ? new NotAPdfException() : new PdfDamagedException(),
        };
    }

    /// <summary>A second, separate copy of the document as opened, sharing its bytes.</summary>
    public DocumentHandle Reopen() => Open(Bytes, Password);

    public nint Document
    {
        get
        {
            ObjectDisposedException.ThrowIf(IsClosed, typeof(PdfDocument));
            return handle;
        }
    }

    /// <summary>The parsed page, good until the gate is released.</summary>
    public nint Page(int index)
    {
        nint document = Document;
        int at = pages.FindIndex(entry => entry.Index == index);
        if (at >= 0)
        {
            var found = pages[at];
            pages.RemoveAt(at);
            pages.Add(found);
            return found.Page;
        }
        nint page = NativeMethods.FPDF_LoadPage(document, index);
        if (page == 0) throw new PdfException($"Page {index + 1} could not be read.");
        if (form != 0) NativeMethods.FORM_OnAfterLoadPage(page, form);
        pages.Add((index, page));
        if (pages.Count > OpenPages)
        {
            ClosePage(pages[0].Page);
            pages.RemoveAt(0);
        }
        return page;
    }

    /// <summary>What draws and names form fields, or 0 for a document without a form.</summary>
    public nint Form
    {
        get
        {
            nint document = Document;
            if (formTried) return form;
            formTried = true;
            if (NativeMethods.FPDF_GetFormType(document) == 0) return 0;

            // FPDF_FORMFILLINFO: a version, then callbacks for interactive use.
            // Fields are only drawn here, so one that does nothing serves for all.
            formInfo = (nint*)NativeMemory.AllocZeroed(64, (nuint)sizeof(nint));
            *(int*)formInfo = 1;
            for (int slot = 2; slot <= 15; slot++) formInfo[slot] = (nint)(delegate* unmanaged[Cdecl]<nint, nint>)&Nothing;
            form = NativeMethods.FPDFDOC_InitFormFillEnvironment(document, formInfo);
            if (form == 0) return 0;
            NativeMethods.FPDF_SetFormFieldHighlightAlpha(form, 0);
            foreach (var (_, page) in pages) NativeMethods.FORM_OnAfterLoadPage(page, form);
            return form;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Nothing(nint info) => 0;

    private void ClosePage(nint page)
    {
        if (form != 0) NativeMethods.FORM_OnBeforeClosePage(page, form);
        NativeMethods.FPDF_ClosePage(page);
    }

    protected override bool ReleaseHandle()
    {
        using (Pdfium.Enter())
        {
            foreach (var (_, page) in pages) ClosePage(page);
            pages.Clear();
            if (form != 0) NativeMethods.FPDFDOC_ExitFormFillEnvironment(form);
            NativeMethods.FPDF_CloseDocument(handle);
        }
        NativeMemory.Free(formInfo);
        pin.Free();
        return true;
    }
}
