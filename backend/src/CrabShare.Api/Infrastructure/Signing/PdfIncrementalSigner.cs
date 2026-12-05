using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CrabShare.Api.Infrastructure.Signing;

/// <summary>
/// Ký PDF theo kiểu cập nhật nối đuôi (incremental update, ISO 32000-1 mục 7.5.6 và 12.8): giữ nguyên mọi byte cũ, nối thêm một trường
/// chữ ký (/FT /Sig) có ô hiển thị, một từ điển chữ ký /adbe.pkcs7.detached và một bảng xref mới. Chữ ký CMS phủ mọi byte của file trừ
/// ô /Contents, nên chữ ký trước vẫn kiểm được sau khi bên sau ký tiếp. Chỉ đọc PDF có bảng xref cổ điển (file SkiaSharp sinh ra).
/// </summary>
public static partial class PdfIncrementalSigner
{
    /// <summary>Số byte dành cho chữ ký CMS (ô /Contents ghi dạng hex nên dài gấp đôi).</summary>
    public const int ContentsBytes = 8192;
    private const string ByteRangePlaceholder = "[0 ********** ********** **********]";

    /// <summary>Ô chữ ký hiện ở lề trên trang cuối: bên A bên trái, bên B bên phải. Chữ trong ô chỉ dùng ASCII (font chuẩn Helvetica).</summary>
    public sealed record Appearance(string FieldName, string Title, string SignerName, DateTimeOffset SignedAt, bool RightSide);

    /// <param name="cms">Nhận đúng các byte được ký (theo /ByteRange), trả về chữ ký CMS dạng DER.</param>
    public static byte[] Sign(byte[] pdf, Appearance look, string signerName, string reason, Func<byte[], byte[]> cms)
    {
        var file = PdfFile.Parse(pdf);
        var rootRef = file.Trailer.Get("/Root") ?? throw new FormatException("PDF thiếu /Root.");
        var rootNum = RefNum(rootRef);
        var catalog = file.ReadDict(rootNum);
        var pageRef = LastPage(file, catalog.Get("/Pages") ?? throw new FormatException("PDF thiếu /Pages."));
        var pageNum = RefNum(pageRef);
        var page = file.ReadDict(pageNum);
        var box = Numbers(page.Get("/MediaBox") ?? "[0 0 595 842]");

        var next = file.Size;
        var sigNum = next++;
        var widgetNum = next++;
        var apNum = next++;
        var fontNum = next++;

        // AcroForm: lần ký đầu tạo mới và gắn vào catalog; lần sau viết bản mới của chính đối tượng đó, thêm trường vào /Fields
        var acroValue = catalog.Get("/AcroForm");
        int acroNum;
        PdfDict acro;
        var catalogChanged = false;
        if (acroValue is not null && IsRef(acroValue))
        {
            acroNum = RefNum(acroValue);
            acro = file.ReadDict(acroNum);
        }
        else
        {
            acroNum = next++;
            acro = acroValue is not null ? PdfDict.ParseText(acroValue) : new PdfDict();
            catalog.Set("/AcroForm", $"{acroNum} 0 R");
            catalogChanged = true;
        }
        var fields = Refs(file.Resolve(acro.Get("/Fields")));
        fields.Add($"{widgetNum} 0 R");
        acro.Set("/Fields", "[" + string.Join(' ', fields) + "]");
        acro.Set("/SigFlags", "3");

        var annots = Refs(file.Resolve(page.Get("/Annots")));
        annots.Add($"{widgetNum} 0 R");
        page.Set("/Annots", "[" + string.Join(' ', annots) + "]");

        // Ô chữ ký: lề trên trang cuối (renderer để trống khoảng 40 pt trên cùng)
        float left = box[0], bottom = box[1], right = box[2], top = box[3];
        const float margin = 56, gap = 14, height = 34;
        var width = (right - left - 2 * margin - gap) / 2;
        var x1 = look.RightSide ? left + margin + width + gap : left + margin;
        var y1 = top - 6 - height;
        var rect = $"[{F(x1)} {F(y1)} {F(x1 + width)} {F(y1 + height)}]";

        var when = look.SignedAt.ToOffset(TimeSpan.FromHours(7));
        var pdfDate = $"(D:{when:yyyyMMddHHmmss}+07'00')";
        var sig = $"<< /Type /Sig /Filter /Adobe.PPKLite /SubFilter /adbe.pkcs7.detached /ByteRange {ByteRangePlaceholder} " +
                  $"/Contents <{new string('0', ContentsBytes * 2)}> /M {pdfDate} /Name {Utf16(signerName)} /Reason {Utf16(reason)} " +
                  $"/Location {Utf16("CrabShare (môi trường giả lập)")} >>";
        var widget = $"<< /Type /Annot /Subtype /Widget /FT /Sig /T ({Esc(look.FieldName)}) /V {sigNum} 0 R /F 132 /Rect {rect} " +
                     $"/P {pageRef} /AP << /N {apNum} 0 R >> >>";
        var ap = AppearanceStream(look, width, height);
        var apDict = $"<< /Type /XObject /Subtype /Form /BBox [0 0 {F(width)} {F(height)}] /Resources << /Font << /F1 {fontNum} 0 R >> >> " +
                     $"/Length {ap.Length} >>\nstream\n{ap}\nendstream";
        var font = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>";

        var objects = new SortedDictionary<int, string>
        {
            [sigNum] = sig, [widgetNum] = widget, [apNum] = apDict, [fontNum] = font,
            [acroNum] = acro.ToString(), [pageNum] = page.ToString(),
        };
        if (catalogChanged) objects[rootNum] = catalog.ToString();

        using var output = new MemoryStream();
        output.Write(pdf);
        if (pdf.Length == 0 || pdf[^1] != (byte)'\n') output.WriteByte((byte)'\n');
        var offsets = new SortedDictionary<int, long>();
        long sigOffset = 0;
        foreach (var (num, body) in objects)
        {
            offsets[num] = output.Position;
            if (num == sigNum) sigOffset = output.Position;
            Write(output, $"{num} 0 obj\n{body}\nendobj\n");
        }

        var xref = output.Position;
        var sb = new StringBuilder("xref\n");
        foreach (var run in Runs(offsets.Keys))
        {
            sb.Append(CultureInfo.InvariantCulture, $"{run[0]} {run.Count}\n");
            foreach (var num in run) sb.Append(CultureInfo.InvariantCulture, $"{offsets[num]:D10} 00000 n\r\n");
        }
        var trailer = new PdfDict();
        trailer.Set("/Size", Math.Max(next, file.Size).ToString(CultureInfo.InvariantCulture));
        trailer.Set("/Root", rootRef);
        if (file.Trailer.Get("/Info") is { } info) trailer.Set("/Info", info);
        if (file.Trailer.Get("/ID") is { } id) trailer.Set("/ID", id);
        trailer.Set("/Prev", file.LastXref.ToString(CultureInfo.InvariantCulture));
        sb.Append("trailer\n").Append(trailer).Append(CultureInfo.InvariantCulture, $"\nstartxref\n{xref}\n%%EOF\n");
        Write(output, sb.ToString());

        // Điền /ByteRange rồi ký: phần được ký là cả file trừ ô <...> của /Contents
        var bytes = output.ToArray();
        var rangeAt = IndexOf(bytes, "/ByteRange ", sigOffset) + "/ByteRange ".Length;
        var contentsAt = IndexOf(bytes, "/Contents <", sigOffset) + "/Contents ".Length;
        var contentsEnd = contentsAt + ContentsBytes * 2 + 2;
        var range = $"[0 {contentsAt} {contentsEnd} {bytes.Length - contentsEnd}]".PadRight(ByteRangePlaceholder.Length);
        Encoding.ASCII.GetBytes(range).CopyTo(bytes, rangeAt);

        byte[] signedPart = [.. bytes.AsSpan(0, contentsAt), .. bytes.AsSpan(contentsEnd)];
        var der = cms(signedPart);
        var hex = Convert.ToHexString(der);
        if (hex.Length > ContentsBytes * 2)
            throw new InvalidOperationException($"Chữ ký CMS dài {der.Length} byte, vượt chỗ dành sẵn {ContentsBytes} byte.");
        Encoding.ASCII.GetBytes(hex).CopyTo(bytes, contentsAt + 1);
        return bytes;
    }

    private static string AppearanceStream(Appearance look, float width, float height)
    {
        var line1 = $"{Ascii(look.Title)} - da ky so (gia lap)";
        var line2 = Ascii(look.SignerName);
        var line3 = $"{look.SignedAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (GMT+7) - CrabShare Test CA";
        return string.Join('\n',
            "q 0.93 0.97 0.94 rg 0 0 " + F(width) + " " + F(height) + " re f",
            "0.13 0.47 0.27 RG 0.8 w 0.4 0.4 " + F(width - 0.8f) + " " + F(height - 0.8f) + " re S Q",
            "BT 0.08 0.30 0.16 rg /F1 7.5 Tf 5 " + F(height - 10) + " Td (" + Esc(line1) + ") Tj",
            "/F1 8.5 Tf 0 -11 Td (" + Esc(Fit(line2, width)) + ") Tj",
            "/F1 6.5 Tf 0 -10 Td (" + Esc(line3) + ") Tj ET");
    }

    // ---------- Đọc PDF ----------

    private sealed class PdfFile
    {
        public string Text { get; private init; } = "";
        public Dictionary<int, long> Offsets { get; } = [];
        public PdfDict Trailer { get; private set; } = new();
        public long LastXref { get; private set; }
        public int Size { get; private set; }

        public static PdfFile Parse(byte[] pdf)
        {
            var file = new PdfFile { Text = Encoding.Latin1.GetString(pdf) };
            var at = file.Text.LastIndexOf("startxref", StringComparison.Ordinal);
            if (at < 0) throw new FormatException("PDF thiếu startxref.");
            var i = at + "startxref".Length;
            file.LastXref = long.Parse(Lexer.Token(file.Text, ref i), CultureInfo.InvariantCulture);
            var seen = new HashSet<long>();
            for (long? xref = file.LastXref; xref is { } pos && seen.Add(pos);)
            {
                var trailer = file.ReadXrefSection((int)pos);
                if (seen.Count == 1)
                {
                    file.Trailer = trailer;
                    file.Size = int.Parse(trailer.Get("/Size") ?? "0", CultureInfo.InvariantCulture);
                }
                xref = trailer.Get("/Prev") is { } prev ? long.Parse(prev, CultureInfo.InvariantCulture) : null;
            }
            return file;
        }

        private PdfDict ReadXrefSection(int pos)
        {
            var i = pos;
            if (Lexer.Token(Text, ref i) != "xref")
                throw new NotSupportedException("PDF dùng xref stream; bộ ký giả lập chỉ đọc bảng xref cổ điển.");
            while (true)
            {
                var save = i;
                var token = Lexer.Token(Text, ref i);
                if (token == "trailer") break;
                if (!int.TryParse(token, CultureInfo.InvariantCulture, out var start))
                    throw new FormatException($"Bảng xref hỏng ở byte {save}.");
                var count = int.Parse(Lexer.Token(Text, ref i), CultureInfo.InvariantCulture);
                for (var k = 0; k < count; k++)
                {
                    var offset = long.Parse(Lexer.Token(Text, ref i), CultureInfo.InvariantCulture);
                    Lexer.Token(Text, ref i);
                    var type = Lexer.Token(Text, ref i);
                    // Đi từ bản mới nhất về cũ: số đối tượng đã gặp thì giữ vị trí mới hơn
                    if (!Offsets.ContainsKey(start + k)) Offsets[start + k] = type == "n" ? offset : -1;
                }
            }
            Lexer.SkipSpace(Text, ref i);
            return PdfDict.Parse(Text, ref i);
        }

        private int ObjectBody(int num)
        {
            if (!Offsets.TryGetValue(num, out var offset) || offset < 0) throw new FormatException($"PDF thiếu đối tượng {num}.");
            var i = (int)offset;
            Lexer.Token(Text, ref i);
            Lexer.Token(Text, ref i);
            if (Lexer.Token(Text, ref i) != "obj") throw new FormatException($"Đối tượng {num} không mở bằng 'obj'.");
            Lexer.SkipSpace(Text, ref i);
            return i;
        }

        public PdfDict ReadDict(int num)
        {
            var i = ObjectBody(num);
            return PdfDict.Parse(Text, ref i);
        }

        /// <summary>Giá trị trực tiếp giữ nguyên; tham chiếu "n g R" thì đọc giá trị của đối tượng đó.</summary>
        public string? Resolve(string? value)
        {
            if (value is null || !IsRef(value)) return value;
            var i = ObjectBody(RefNum(value));
            return Lexer.Value(Text, ref i);
        }
    }

    private static string LastPage(PdfFile file, string pagesRef)
    {
        var node = file.ReadDict(RefNum(pagesRef));
        for (var depth = 0; depth < 32; depth++)
        {
            var kids = Refs(file.Resolve(node.Get("/Kids")));
            if (kids.Count == 0) throw new FormatException("Cây trang rỗng.");
            var last = kids[^1];
            var child = file.ReadDict(RefNum(last));
            if (child.Get("/Type") == "/Page") return last;
            node = child;
        }
        throw new FormatException("Cây trang quá sâu.");
    }

    /// <summary>Từ điển PDF giữ thứ tự khoá, giá trị là đoạn văn bản thô (đọc sao ghi vậy).</summary>
    private sealed class PdfDict
    {
        private readonly List<KeyValuePair<string, string>> entries = [];

        public string? Get(string key) => entries.FirstOrDefault(e => e.Key == key).Value;

        public void Set(string key, string value)
        {
            var at = entries.FindIndex(e => e.Key == key);
            if (at >= 0) entries[at] = new(key, value);
            else entries.Add(new(key, value));
        }

        public static PdfDict Parse(string s, ref int i)
        {
            if (string.CompareOrdinal(s, i, "<<", 0, 2) != 0) throw new FormatException($"Cần '<<' ở byte {i}.");
            i += 2;
            var dict = new PdfDict();
            while (true)
            {
                Lexer.SkipSpace(s, ref i);
                if (string.CompareOrdinal(s, i, ">>", 0, 2) == 0) { i += 2; return dict; }
                var key = Lexer.Value(s, ref i);
                if (!key.StartsWith('/')) throw new FormatException($"Khoá từ điển sai ở byte {i}.");
                Lexer.SkipSpace(s, ref i);
                dict.entries.Add(new(key, Lexer.Value(s, ref i)));
            }
        }

        public static PdfDict ParseText(string text)
        {
            var i = 0;
            return Parse(text, ref i);
        }

        public override string ToString() => "<< " + string.Join(' ', entries.Select(e => e.Key + " " + e.Value)) + " >>";
    }

    private static class Lexer
    {
        private static bool IsSpace(char c) => c is ' ' or '\n' or '\r' or '\t' or '\f' or '\0';
        private static bool IsDelimiter(char c) => IsSpace(c) || c is '(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%';

        public static void SkipSpace(string s, ref int i)
        {
            while (i < s.Length)
            {
                if (IsSpace(s[i])) i++;
                else if (s[i] == '%') { while (i < s.Length && s[i] != '\n' && s[i] != '\r') i++; }
                else break;
            }
        }

        /// <summary>Một từ thường (số, từ khoá) sau khi bỏ khoảng trắng.</summary>
        public static string Token(string s, ref int i)
        {
            SkipSpace(s, ref i);
            var start = i;
            while (i < s.Length && !IsDelimiter(s[i])) i++;
            return s[start..i];
        }

        /// <summary>Đọc một giá trị PDF bất kỳ và trả về nguyên văn; số theo sau là "g R" thì gộp thành tham chiếu.</summary>
        public static string Value(string s, ref int i)
        {
            SkipSpace(s, ref i);
            var start = i;
            var c = s[i];
            if (c == '<' && i + 1 < s.Length && s[i + 1] == '<')
            {
                PdfDict.Parse(s, ref i);
                return s[start..i];
            }
            if (c == '<')
            {
                i = s.IndexOf('>', i) + 1;
                return s[start..i];
            }
            if (c == '(')
            {
                var depth = 0;
                for (; i < s.Length; i++)
                {
                    if (s[i] == '\\') { i++; continue; }
                    if (s[i] == '(') depth++;
                    else if (s[i] == ')' && --depth == 0) { i++; break; }
                }
                return s[start..i];
            }
            if (c == '[')
            {
                i++;
                while (true)
                {
                    SkipSpace(s, ref i);
                    if (s[i] == ']') { i++; return s[start..i]; }
                    Value(s, ref i);
                }
            }
            if (c == '/')
            {
                i++;
                while (i < s.Length && !IsDelimiter(s[i])) i++;
                return s[start..i];
            }
            var token = Token(s, ref i);
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                var save = i;
                var gen = Token(s, ref i);
                var r = Token(s, ref i);
                if (int.TryParse(gen, NumberStyles.None, CultureInfo.InvariantCulture, out _) && r == "R") return s[start..i];
                i = save;
            }
            return token;
        }
    }

    // ---------- Tiện ích ----------

    private static bool IsRef(string value) => RefPattern().IsMatch(value.Trim());
    private static int RefNum(string value) => int.Parse(RefPattern().Match(value.Trim()).Groups[1].Value, CultureInfo.InvariantCulture);

    private static List<string> Refs(string? array) =>
        array is null ? [] : RefsPattern().Matches(array).Select(m => $"{m.Groups[1].Value} {m.Groups[2].Value} R").ToList();

    private static float[] Numbers(string array) =>
        NumberPattern().Matches(array).Select(m => float.Parse(m.Value, CultureInfo.InvariantCulture)).Take(4).ToArray();

    private static IEnumerable<List<int>> Runs(IEnumerable<int> sorted)
    {
        List<int>? run = null;
        foreach (var n in sorted)
        {
            if (run is not null && n == run[^1] + 1) { run.Add(n); continue; }
            if (run is not null) yield return run;
            run = [n];
        }
        if (run is not null) yield return run;
    }

    private static int IndexOf(byte[] data, string marker, long from)
    {
        var needle = Encoding.ASCII.GetBytes(marker);
        var at = data.AsSpan((int)from).IndexOf(needle);
        if (at < 0) throw new InvalidOperationException($"Không tìm thấy {marker} trong đối tượng chữ ký.");
        return (int)from + at;
    }

    private static void Write(Stream output, string text) => output.Write(Encoding.Latin1.GetBytes(text));

    private static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Esc(string text) => text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    /// <summary>Chuỗi văn bản PDF dạng UTF-16BE có BOM, ghi hex (giữ được tiếng Việt).</summary>
    private static string Utf16(string text) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">";

    /// <summary>Bỏ dấu tiếng Việt cho chữ trong ô chữ ký (font chuẩn Helvetica chỉ có bảng mã WinAnsi).</summary>
    public static string Ascii(string text)
    {
        var decomposed = text.Replace('đ', 'd').Replace('Đ', 'D').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch switch { '—' or '–' => '-', < ' ' or > '~' => '?', _ => ch });
        }
        return sb.ToString();
    }

    private static string Fit(string text, float width)
    {
        var max = (int)((width - 10) / 4.6f);
        return text.Length <= max ? text : text[..Math.Max(0, max - 3)] + "...";
    }

    [GeneratedRegex(@"^(\d+)\s+(\d+)\s+R$")]
    private static partial Regex RefPattern();
    [GeneratedRegex(@"(\d+)\s+(\d+)\s+R")]
    private static partial Regex RefsPattern();
    [GeneratedRegex(@"-?\d+(\.\d+)?")]
    private static partial Regex NumberPattern();
}
