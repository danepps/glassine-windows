using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Glassine.App.Services;

/// <summary>
/// "Is this a word?", answered by Windows' spelling checker, as the Mac app
/// asks its own: in the reader's language or in English.
/// </summary>
internal static partial class WordList
{
    private static readonly Lazy<ISpellChecker[]> checkers = new(Open);

    /// <summary>What answers the question, or null when Windows has no dictionary. The first call loads one, so not on the interface's thread.</summary>
    public static Func<string, bool>? Find() => checkers.Value.Length > 0 ? Contains : null;

    private static bool Contains(string word)
    {
        // A checker takes most single letters for words, which would keep the
        // hyphen of a syllable break after one.
        if (word.Length < 2) return false;
        lock (checkers) return Array.Exists(checkers.Value, checker => IsClean(checker, word));
    }

    private static bool IsClean(ISpellChecker checker, string word)
    {
        checker.Check(word).Next(out nint error);
        if (error == 0) return true;
        Marshal.Release(error);
        return false;
    }

    private static ISpellChecker[] Open()
    {
        const uint inProcess = 1;
        if (CoCreateInstance(new("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"), 0, inProcess, typeof(ISpellCheckerFactory).GUID, out var factory) < 0) return [];
        try
        {
            return [.. ((string[])[CultureInfo.CurrentUICulture.Name, "en-US"]).Distinct()
                .Where(language => language.Length > 0 && factory.IsSupported(language)).Select(factory.CreateSpellChecker)];
        }
        catch (COMException)
        {
            return [];
        }
    }

    [LibraryImport("ole32")]
    private static partial int CoCreateInstance(in Guid type, nint outer, uint context, in Guid asked, out ISpellCheckerFactory made);

    // From spellcheck.h, as far as they are used.

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("8E018A9D-2415-4677-BF08-794EA61F94BB")]
    internal partial interface ISpellCheckerFactory
    {
        nint SupportedLanguages();
        [return: MarshalAs(UnmanagedType.Bool)] bool IsSupported(string language);
        ISpellChecker CreateSpellChecker(string language);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16), Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B")]
    internal partial interface ISpellChecker
    {
        nint LanguageTag();
        IEnumSpellingError Check(string text);
    }

    [GeneratedComInterface, Guid("803E3BD4-2828-4410-8290-418D1D73C762")]
    internal partial interface IEnumSpellingError
    {
        /// <summary>Gives no error object, and S_FALSE, when there are no more.</summary>
        [PreserveSig] int Next(out nint error);
    }
}
