namespace Glassine.Pdf;

/// <summary>A PDF that could not be opened, read or written.</summary>
public class PdfException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The file needs a password, or the one given is wrong.</summary>
public sealed class PdfPasswordException(bool passwordWasGiven)
    : PdfException(passwordWasGiven ? "The password is not right for this PDF." : "This PDF needs a password.")
{
    /// <summary>False when no password was given at all: ask for one, without saying it was wrong.</summary>
    public bool PasswordWasGiven { get; } = passwordWasGiven;
}

/// <summary>The file begins like a PDF but cannot be read as one.</summary>
public sealed class PdfDamagedException() : PdfException("This PDF is damaged and could not be opened.");

/// <summary>The file is not a PDF at all.</summary>
public sealed class NotAPdfException() : PdfException("This file is not a PDF.");

/// <summary>The file is protected in a way PDFium does not support.</summary>
public sealed class PdfUnsupportedSecurityException()
    : PdfException("This PDF is protected in a way that is not supported.");

/// <summary>An edit was asked for that this document or annotation does not allow.</summary>
public sealed class PdfReadOnlyException(string message) : PdfException(message);
