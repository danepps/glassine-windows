using System.Buffers;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Glassine.Pdf;

/// <summary>The file is not built the way <see cref="PdfObjectFile"/> expects. Never leaves this library.</summary>
internal sealed class PdfShapeException(string message) : Exception(message);

// A PDF's own values. Anything not looked into keeps the bytes it was written
// with, so that writing an object again changes nothing but what was asked.

internal abstract class PdfItem
{
    public abstract void WriteTo(ArrayBufferWriter<byte> output);
}

/// <summary>A number, a string, <c>true</c>, <c>false</c> or <c>null</c>, as written.</summary>
internal sealed class PdfToken(byte[] raw) : PdfItem
{
    public static PdfToken Null { get; } = new("null"u8.ToArray());

    public byte[] Raw { get; } = raw;

    public bool IsNull => Raw.AsSpan().SequenceEqual("null"u8);

    public double? Number => double.TryParse(Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;

    /// <summary>A string with no characters in it. One may still hold a byte order mark.</summary>
    public bool IsEmptyString
    {
        get
        {
            if (Raw[0] == '(') return Raw.AsSpan(1, Raw.Length - 2) is [] or [0xFE, 0xFF];
            if (Raw[0] != '<') return false;
            string digits = string.Concat(Encoding.Latin1.GetString(Raw, 1, Raw.Length - 2).Where(char.IsAsciiHexDigit));
            return digits.Length == 0 || digits.Equals("FEFF", StringComparison.OrdinalIgnoreCase);
        }
    }

    public static PdfToken Of(double value) => new(Encoding.ASCII.GetBytes(Math.Round(value, 3).ToString("0.###", CultureInfo.InvariantCulture)));

    /// <summary>Plain ASCII as it is, and anything else in UTF-16 with its mark.</summary>
    public static PdfToken Of(string text)
    {
        if (!text.AsSpan().ContainsAnyExceptInRange(' ', '~'))
            return new(Encoding.ASCII.GetBytes("(" + text.Replace(@"\", @"\\").Replace("(", @"\(").Replace(")", @"\)") + ")"));
        return new(Encoding.ASCII.GetBytes("<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">"));
    }

    public override void WriteTo(ArrayBufferWriter<byte> output) => output.Write(Raw);
}

/// <param name="raw">As written, slash included.</param>
internal sealed class PdfName(byte[] raw) : PdfItem
{
    public PdfName(string name) : this(Encoding.ASCII.GetBytes("/" + name)) { }

    /// <summary>With <c>#20</c> and its like undone, one character to a byte.</summary>
    public string Text { get; } = Decode(raw);

    private static string Decode(byte[] raw)
    {
        var text = new StringBuilder(raw.Length);
        for (int at = 1; at < raw.Length; at++)
        {
            if (raw[at] == '#' && at + 2 < raw.Length && char.IsAsciiHexDigit((char)raw[at + 1]) && char.IsAsciiHexDigit((char)raw[at + 2]))
            {
                text.Append((char)Convert.ToByte(Encoding.ASCII.GetString(raw, at + 1, 2), 16));
                at += 2;
            }
            else text.Append((char)raw[at]);
        }
        return text.ToString();
    }

    public override void WriteTo(ArrayBufferWriter<byte> output) => output.Write(raw);
}

internal sealed class PdfReference(int number, int generation) : PdfItem
{
    public int Number { get; } = number;

    public override void WriteTo(ArrayBufferWriter<byte> output) =>
        output.Write(Encoding.ASCII.GetBytes(string.Create(CultureInfo.InvariantCulture, $"{Number} {generation} R")));
}

internal sealed class PdfArray(List<PdfItem> items) : PdfItem
{
    public List<PdfItem> Items { get; } = items;

    public override void WriteTo(ArrayBufferWriter<byte> output)
    {
        output.Write("["u8);
        for (int index = 0; index < Items.Count; index++)
        {
            if (index > 0) output.Write(" "u8);
            Items[index].WriteTo(output);
        }
        output.Write("]"u8);
    }
}

internal sealed class PdfDictionary : PdfItem
{
    private readonly List<(PdfName Key, PdfItem Value)> entries = [];

    public IEnumerable<PdfItem> Values => entries.Select(entry => entry.Value);

    public PdfItem? this[string key]
    {
        get => entries.Find(entry => entry.Key.Text == key).Value;
        set => Set(new PdfName(key), value);
    }

    /// <summary>Replaces, adds, or with null removes. Of a key given twice the last counts, as in PDFium.</summary>
    public void Set(PdfName key, PdfItem? value)
    {
        int at = entries.FindIndex(entry => entry.Key.Text == key.Text);
        if (value is null)
        {
            if (at >= 0) entries.RemoveAt(at);
        }
        else if (at >= 0) entries[at] = (entries[at].Key, value);
        else entries.Add((key, value));
    }

    public PdfDictionary Copy()
    {
        var copy = new PdfDictionary();
        copy.entries.AddRange(entries);
        return copy;
    }

    public override void WriteTo(ArrayBufferWriter<byte> output)
    {
        output.Write("<<"u8);
        foreach (var (key, value) in entries)
        {
            key.WriteTo(output);
            output.Write(" "u8);
            value.WriteTo(output);
        }
        output.Write(">>"u8);
    }
}

/// <summary>A new stream, compressed. Only to be added as an object of its own.</summary>
internal sealed class PdfNewStream : PdfItem
{
    private readonly PdfDictionary dictionary = new();
    private readonly byte[] data;

    public PdfNewStream(byte[] content)
    {
        using var packed = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(content);
        data = packed.ToArray();
        dictionary["Filter"] = new PdfName("FlateDecode");
        dictionary["Length"] = PdfToken.Of(data.Length);
    }

    public override void WriteTo(ArrayBufferWriter<byte> output)
    {
        dictionary.WriteTo(output);
        output.Write("\nstream\n"u8);
        output.Write(data);
        output.Write("\nendstream"u8);
    }
}

/// <summary>A numbered object of the file.</summary>
/// <param name="dataAt">Where a stream's data begins in the file. Null when it is not a stream.</param>
internal sealed class PdfIndirectObject(int number, int generation, PdfItem value, int? dataAt = null)
{
    public int Number { get; } = number;
    public int Generation { get; } = generation;
    public PdfItem Value { get; } = value;

    public int? DataAt { get; } = dataAt;

    /// <summary>It has data after its dictionary, which is not kept: it cannot be written again.</summary>
    public bool IsStream => DataAt is not null;

    public PdfReference Reference => new(Number, Generation);
}

/// <summary>
/// The objects of a PDF, for the few changes PDFium has no function for. The
/// file's own bytes are never touched: changed and new objects go in a section
/// after them, as the format provides for (ISO 32000-1, 7.5.6).
/// </summary>
/// <remarks>
/// It reads what PDFium and Chromium write, and refuses the rest with a
/// <see cref="PdfShapeException"/>: compressed cross-references, encryption,
/// and anything damaged. A full save by PDFium turns any file it can open,
/// unless encrypted, into one that can be read here.
/// </remarks>
internal sealed class PdfObjectFile
{
    private const int DeepestItem = 64, MostPageLevels = 64;

    private readonly byte[] bytes;
    private readonly long lastSection;
    private readonly Dictionary<int, (long Offset, int Generation, bool InUse)> places = [];
    private readonly Dictionary<int, PdfIndirectObject?> read = [];
    private readonly SortedDictionary<int, PdfIndirectObject> changed = [];
    private readonly PdfDictionary trailer;
    private int nextNumber;

    /// <exception cref="PdfShapeException"/>
    public PdfObjectFile(byte[] bytes)
    {
        this.bytes = bytes;
        // With anything before the header it is unclear where offsets count from.
        if (!bytes.AsSpan().StartsWith("%PDF-"u8)) throw new PdfShapeException("It does not begin with a PDF header.");
        int tail = Math.Max(0, bytes.Length - 2048), mark = bytes.AsSpan(tail).LastIndexOf("startxref"u8);
        if (mark < 0) throw new PdfShapeException("It has no cross-reference offset.");
        lastSection = new Scanner(bytes, tail + mark + 9).Integer();

        var seen = new HashSet<long>();
        for (long? section = lastSection; section is { } offset;)
        {
            if (offset < 0 || offset >= bytes.Length || !seen.Add(offset)) throw new PdfShapeException("A cross-reference offset is wrong.");
            var found = ReadSection((int)offset);
            trailer ??= found;
            if (found["Encrypt"] is not null) throw new PdfShapeException("It is encrypted.");
            if (found["XRefStm"] is not null) throw new PdfShapeException("Its cross-references are compressed.");
            section = found["Prev"] is { } previous ? (long)(Number(previous) ?? throw new PdfShapeException("A cross-reference offset is wrong.")) : null;
        }
        double size = Number(trailer!["Size"]) ?? 0;
        nextNumber = Math.Max(size is > 0 and < 10_000_000 ? (int)size : 1, places.Keys.DefaultIfEmpty(0).Max() + 1);
        Catalog = Object(trailer["Root"]) is { Value: PdfDictionary } root ? root : throw new PdfShapeException("It has no catalog.");
    }

    public PdfIndirectObject Catalog { get; }

    public bool IsChanged => changed.Count > 0;

    private PdfDictionary ReadSection(int offset)
    {
        var scan = new Scanner(bytes, offset);
        if (!scan.TakeWord("xref"u8)) throw new PdfShapeException("Its cross-references are compressed or missing.");
        while (!scan.TakeWord("trailer"u8))
        {
            long first = scan.Integer(), count = scan.Integer();
            if (first < 0 || count < 0 || first + count > 10_000_000) throw new PdfShapeException("A cross-reference table is wrong.");
            for (long number = first; number < first + count; number++)
            {
                long place = scan.Integer(), generation = scan.Integer();
                bool inUse = scan.TakeWord("n"u8);
                if (!inUse && !scan.TakeWord("f"u8) || generation is < 0 or > 65535) throw new PdfShapeException("A cross-reference table is wrong.");
                places.TryAdd((int)number, (place, (int)generation, inUse)); // the newest section is read first
            }
        }
        return scan.Item(0) as PdfDictionary ?? throw new PdfShapeException("A trailer is missing.");
    }

    private static double? Number(PdfItem? item) => (item as PdfToken)?.Number;

    /// <summary>What a reference names; null for anything else, and for an object that is not there.</summary>
    public PdfIndirectObject? Object(PdfItem? reference)
    {
        if (reference is not PdfReference { Number: var number }) return null;
        if (read.TryGetValue(number, out var known)) return known;
        PdfIndirectObject? found = null;
        if (places.TryGetValue(number, out var place) && place.InUse)
        {
            if (place.Offset <= 0 || place.Offset >= bytes.Length) throw new PdfShapeException($"Object {number} is not where it should be.");
            var scan = new Scanner(bytes, (int)place.Offset);
            if (scan.Integer() != number || scan.Integer() != place.Generation || !scan.TakeWord("obj"u8))
                throw new PdfShapeException($"Object {number} is not where it should be.");
            var value = scan.Item(0);
            bool isStream = scan.TakeWord("stream"u8);
            if (!isStream && !scan.TakeWord("endobj"u8)) throw new PdfShapeException($"Object {number} has no end.");
            found = new(number, place.Generation, value, isStream ? scan.DataAt() : null);
        }
        read.Add(number, found);
        return found;
    }

    /// <summary>
    /// The value itself, through any references, and the object it is written
    /// in, which is the one to pass to <see cref="Change"/>.
    /// </summary>
    public (PdfItem? Item, PdfIndirectObject Owner) Resolve(PdfItem? item, PdfIndirectObject owner)
    {
        for (int step = 0; item is PdfReference; step++)
        {
            if (step == DeepestItem) throw new PdfShapeException("A reference leads back to itself.");
            var target = Object(item);
            if (target is null) return (null, owner);
            (item, owner) = (target.Value, target);
        }
        return (item is PdfToken { IsNull: true } ? null : item, owner);
    }

    /// <summary>Every object the file came with, but for any that cannot be read.</summary>
    public IEnumerable<PdfIndirectObject> All()
    {
        foreach (int number in places.Keys.Order())
        {
            PdfIndirectObject? item;
            try { item = Object(new PdfReference(number, 0)); }
            catch (PdfShapeException) { continue; }
            if (item is not null) yield return item;
        }
    }

    /// <summary>What a stream holds, unpacked. Null when it is too much, damaged, or packed in a way not known here.</summary>
    public byte[]? Content(PdfIndirectObject stream, int most)
    {
        if (stream is not { DataAt: { } start, Value: PdfDictionary dictionary }) return null;
        if (Number(Resolve(dictionary["Length"], stream).Item) is not (>= 0 and var length) || length > bytes.Length - start) return null;
        var data = bytes.AsSpan(start, (int)length);
        if (!bytes.AsSpan(start + (int)length).TrimStart("\r\n"u8).StartsWith("endstream"u8)) return null;
        if (dictionary["DecodeParms"] is not null) return null;
        var filter = Resolve(dictionary["Filter"], stream).Item;
        if (filter is null) return data.Length <= most ? data.ToArray() : null;
        if (filter is PdfArray { Items: [var only] }) filter = only;
        if (filter is not PdfName { Text: "FlateDecode" }) return null;
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(bytes, start, (int)length), CompressionMode.Decompress);
            var content = new byte[most + 1];
            int read = zlib.ReadAtLeast(content, content.Length, throwOnEndOfStream: false);
            return read <= most ? content[..read] : null;
        }
        catch (InvalidDataException) { return null; }
    }

    /// <summary>The page objects, in order.</summary>
    public List<PdfIndirectObject> Pages()
    {
        var pages = new List<PdfIndirectObject>();
        var seen = new HashSet<int>();
        Visit(((PdfDictionary)Catalog.Value)["Pages"], 0);
        return pages;

        void Visit(PdfItem? reference, int depth)
        {
            if (depth > MostPageLevels || Object(reference) is not { Value: PdfDictionary node } item || !seen.Add(item.Number))
                throw new PdfShapeException("Its pages are not in order.");
            if (Resolve(node["Kids"], item).Item is PdfArray kids)
                foreach (var kid in kids.Items) Visit(kid, depth + 1);
            else pages.Add(item);
        }
    }

    /// <summary>Marks an object whose value has been changed in place to be written again.</summary>
    public void Change(PdfIndirectObject item)
    {
        if (item.IsStream) throw new PdfShapeException($"Object {item.Number} is a stream where none should be.");
        changed[item.Number] = item;
    }

    public PdfIndirectObject Add(PdfItem value)
    {
        while (read.ContainsKey(nextNumber)) nextNumber++; // something may refer to an object that is not there
        var item = new PdfIndirectObject(nextNumber++, 0, value);
        read.Add(item.Number, item);
        Change(item);
        return item;
    }

    /// <summary>The file with a section of the changed and new objects after it.</summary>
    public byte[] ToBytes()
    {
        var output = new ArrayBufferWriter<byte>(bytes.Length + 4096);
        output.Write(bytes);
        if (bytes[^1] is not ((byte)'\n' or (byte)'\r')) output.Write("\n"u8);
        var offsets = new List<(PdfIndirectObject Item, int Offset)>(changed.Count);
        foreach (var item in changed.Values)
        {
            offsets.Add((item, output.WrittenCount));
            Text($"{item.Number} {item.Generation} obj\n");
            item.Value.WriteTo(output);
            Text($"\nendobj\n");
        }

        int section = output.WrittenCount;
        Text($"xref\n");
        for (int start = 0; start < offsets.Count;)
        {
            int end = start + 1;
            while (end < offsets.Count && offsets[end].Item.Number == offsets[end - 1].Item.Number + 1) end++;
            Text($"{offsets[start].Item.Number} {end - start}\n");
            for (; start < end; start++) Text($"{offsets[start].Offset:0000000000} {offsets[start].Item.Generation:00000} n\r\n");
        }
        var last = trailer.Copy();
        last["Size"] = PdfToken.Of(nextNumber);
        last["Prev"] = PdfToken.Of(lastSection);
        Text($"trailer\n");
        last.WriteTo(output);
        Text($"\nstartxref\n{section}\n%%EOF\n");
        return output.WrittenSpan.ToArray();

        void Text(FormattableString text) => output.Write(Encoding.ASCII.GetBytes(text.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Reads one value after another. Every read is checked against the end of the file.</summary>
    private ref struct Scanner(byte[] bytes, int at)
    {
        private static readonly SearchValues<byte> Ends = SearchValues.Create("\0\t\n\f\r ()<>[]{}/%"u8);
        private static readonly SearchValues<byte> Spaces = SearchValues.Create("\0\t\n\f\r "u8);
        private int at = at;

        private readonly ReadOnlySpan<byte> Rest => bytes.AsSpan(at);

        private void SkipSpace()
        {
            while (true)
            {
                int next = Rest.IndexOfAnyExcept(Spaces);
                at = next < 0 ? bytes.Length : at + next;
                if (at == bytes.Length || bytes[at] != '%') return;
                int end = Rest.IndexOfAny((byte)'\r', (byte)'\n');
                at = end < 0 ? bytes.Length : at + end;
            }
        }

        /// <summary>What is left up to the next space or delimiter; empty at a delimiter.</summary>
        private readonly ReadOnlySpan<byte> Word()
        {
            int end = Rest.IndexOfAny(Ends);
            return end < 0 ? Rest : Rest[..end];
        }

        public bool TakeWord(ReadOnlySpan<byte> word)
        {
            SkipSpace();
            if (!Word().SequenceEqual(word)) return false;
            at += word.Length;
            return true;
        }

        private bool TryInteger(out long value)
        {
            SkipSpace();
            var word = Word();
            value = 0;
            if (word.Length is 0 or > 15 || word.ContainsAnyExceptInRange((byte)'0', (byte)'9')) return false;
            foreach (byte digit in word) value = value * 10 + (digit - '0');
            at += word.Length;
            return true;
        }

        /// <summary>Right after the word <c>stream</c>: past the end of its line, where the data begins.</summary>
        public readonly int DataAt() => at + (Rest.StartsWith("\r\n"u8) ? 2 : Rest.StartsWith("\n"u8) ? 1 : 0);

        public long Integer() => TryInteger(out long value) ? value : throw new PdfShapeException($"There is no number at {at}.");

        public PdfItem Item(int depth)
        {
            if (depth > DeepestItem) throw new PdfShapeException("Its values are nested too deeply.");
            SkipSpace();
            if (at == bytes.Length) throw new PdfShapeException("It ends in the middle of a value.");
            switch (bytes[at])
            {
                case (byte)'/':
                    return Name();
                case (byte)'(':
                    return LiteralString();
                case (byte)'[':
                    at++;
                    var items = new List<PdfItem>();
                    while (!Take("]"u8)) items.Add(Item(depth + 1));
                    return new PdfArray(items);
                case (byte)'<' when Rest.StartsWith("<<"u8):
                    at += 2;
                    var entries = new PdfDictionary();
                    while (!Take(">>"u8))
                    {
                        if (at == bytes.Length || bytes[at] != '/') throw new PdfShapeException($"There is no name at {at}.");
                        var key = Name();
                        entries.Set(key, Item(depth + 1));
                    }
                    return entries;
                case (byte)'<':
                    int end = Rest.IndexOf((byte)'>');
                    if (end < 0) throw new PdfShapeException("A string has no end.");
                    return Token(end + 1);
            }

            int start = at;
            if (TryInteger(out long number))
            {
                int after = at;
                if (number is > 0 and < 10_000_000 && TryInteger(out long generation) && generation <= 65535 && TakeWord("R"u8))
                    return new PdfReference((int)number, (int)generation);
                at = after;
                return new PdfToken(bytes[start..after]);
            }
            var word = Word();
            if (!word.SequenceEqual("true"u8) && !word.SequenceEqual("false"u8) && !word.SequenceEqual("null"u8)
                && (word.Length == 0 || word.ContainsAnyExcept("+-.0123456789"u8)))
                throw new PdfShapeException($"There is no value at {at}.");
            return Token(word.Length);
        }

        private bool Take(ReadOnlySpan<byte> mark)
        {
            SkipSpace();
            if (!Rest.StartsWith(mark)) return false;
            at += mark.Length;
            return true;
        }

        private PdfToken Token(int length)
        {
            at += length;
            return new(bytes[(at - length)..at]);
        }

        private PdfName Name()
        {
            int start = at++;
            at += Word().Length;
            return new(bytes[start..at]);
        }

        private PdfToken LiteralString()
        {
            int open = 0;
            for (int end = at; end < bytes.Length; end++)
            {
                switch (bytes[end])
                {
                    case (byte)'\\': end++; break;
                    case (byte)'(': open++; break;
                    case (byte)')' when --open == 0: return Token(end + 1 - at);
                }
            }
            throw new PdfShapeException("A string has no end.");
        }
    }
}
