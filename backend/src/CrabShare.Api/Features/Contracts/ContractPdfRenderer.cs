using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace CrabShare.Api.Features.Contracts;

/// <summary>
/// Dựng file PDF hợp đồng từ mẫu Markdown đã điền dữ liệu (TH-08), bằng SkiaSharp có sẵn trong dự án (không thêm thư viện).
/// Cú pháp mẫu dùng được:
///   <c># </c> tên hợp đồng (căn giữa) · <c>## </c> điều, phụ lục · <c>### </c> mục nhỏ · <c>&gt; </c> ghi chú chữ nhỏ · <c>&gt;&gt; </c> công thức (khung xám)
///   <c>- </c> gạch đầu dòng · <c>1. </c>, <c>a) </c> khoản, điểm (thụt lề treo; mỗi 2 dấu cách đầu dòng thụt thêm một mức)
///   <c>^^ </c> dòng căn giữa chữ đậm · <c>^ </c> dòng căn giữa · <c>^&gt; </c> dòng căn phải
///   <c>| a | b |</c> bảng: dòng <c>|---|-----:|</c> cho độ rộng cột theo số gạch và căn phải bằng dấu hai chấm; các dòng trước nó là tiêu đề bảng
///   <c>---</c> sang trang mới · <c>[[chu_ky]]</c> khung chữ ký hai bên · <c>**chữ đậm**</c> trong dòng.
/// Mẫu có <c>[[chu_ky]]</c> là mẫu đầy đủ (từ CT-2026-03): tự có quốc hiệu và số hợp đồng nên không in thêm dòng số hợp đồng ở đầu trang.
/// Mẫu cũ (CT-2026-01, CT-2026-02) giữ cách in cũ: dòng số hợp đồng ở đầu, chỗ ký ở cuối.
/// Font Plus Jakarta Sans (giấy phép OFL, có đủ dấu tiếng Việt) nằm trong Reference/Fonts của project (bản sao font web), copy ra output khi build.
/// Thời điểm trong metadata lấy theo lúc lập hợp đồng, nên cùng dữ liệu cho cùng một file.
/// </summary>
public sealed partial class ContractPdfRenderer
{
    public const string SignatureMarker = "[[chu_ky]]";

    private const float PageWidth = 595, PageHeight = 842, Margin = 56, FooterY = PageHeight - 32, BottomLimit = FooterY - 24;
    private const float ContentWidth = PageWidth - 2 * Margin;
    private const float Body = 10.5f, Small = 9, LevelIndent = 16;

    private static readonly SKColor Ink = new(0x1F, 0x29, 0x37), Muted = new(0x6B, 0x72, 0x80), Warn = new(0xB4, 0x23, 0x18);
    private static readonly SKColor Grid = new(0x9C, 0xA3, 0xAF), HeadFill = new(0xF1, 0xF3, 0xF5), FormulaFill = new(0xF7, 0xF7, 0xF8);
    private readonly SKTypeface regular = Load("jakarta-400.ttf");
    private readonly SKTypeface bold = Load("jakarta-700.ttf");

    /// <summary>Bản nháp hợp đồng: thông báo bản demo, nội dung mẫu đã điền, chỗ ký.</summary>
    public byte[] Render(ContractDocument doc)
    {
        var items = Layout(doc);
        var pages = items.Max(l => l.Page) + 1;
        using var output = new MemoryStream();
        var meta = SKDocumentPdfMetadata.Default;
        meta.Title = $"Hợp đồng {doc.ContractNo}";
        meta.Subject = $"Hợp đồng hợp tác theo mẫu {doc.TemplateVersion}";
        meta.Author = "CrabShare (điều phối, không là một bên)";
        meta.Creator = meta.Producer = "CrabShare";
        meta.Creation = meta.Modified = doc.CreatedAt.UtcDateTime;
        using (var pdf = SKDocument.CreatePdf(output, meta))
        {
            for (var page = 0; page < pages; page++)
            {
                var canvas = pdf.BeginPage(PageWidth, PageHeight);
                // Khung vẽ trước, chữ vẽ sau để chữ không bị nền che
                foreach (var box in items.OfType<Box>().Where(b => b.Page == page))
                {
                    if (box.Fill is { } fillColor)
                    {
                        using var fill = new SKPaint { Color = fillColor, Style = SKPaintStyle.Fill };
                        canvas.DrawRect(box.Rect, fill);
                    }
                    if (box.Stroke is { } strokeColor)
                    {
                        using var dash = box.Dashed ? SKPathEffect.CreateDash([4, 3], 0) : null;
                        using var stroke = new SKPaint { Color = strokeColor, Style = SKPaintStyle.Stroke, StrokeWidth = box.Width, PathEffect = dash, IsAntialias = true };
                        canvas.DrawRect(box.Rect, stroke);
                    }
                }
                foreach (var line in items.OfType<Text>().Where(l => l.Page == page))
                {
                    using var font = new SKFont(line.Bold ? bold : regular, line.Size);
                    using var paint = new SKPaint { Color = line.Color, IsAntialias = true };
                    canvas.DrawText(line.Value, line.X, line.Y, SKTextAlign.Left, font, paint);
                }
                using var footerFont = new SKFont(regular, 8);
                using var footerPaint = new SKPaint { Color = Muted, IsAntialias = true };
                var footer = $"Hợp đồng {doc.ContractNo} · Mẫu {doc.TemplateVersion} · Trang {page + 1}/{pages}";
                canvas.DrawText(footer, (PageWidth - footerFont.MeasureText(footer)) / 2, FooterY, SKTextAlign.Left, footerFont, footerPaint);
                pdf.EndPage();
            }
            pdf.Close();
        }
        return output.ToArray();
    }

    private abstract record Item(int Page);
    private sealed record Text(int Page, float X, float Y, string Value, float Size, bool Bold, SKColor Color) : Item(Page);
    private sealed record Box(int Page, SKRect Rect, SKColor? Fill, SKColor? Stroke, float Width = 0.6f, bool Dashed = false) : Item(Page);

    /// <summary>Một đoạn chữ cùng kiểu (thường hoặc đậm) trong một dòng.</summary>
    private readonly record struct Run(string Value, bool Bold);

    private enum Align { Left, Center, Right }

    private List<Item> Layout(ContractDocument doc)
    {
        var items = new List<Item>();
        var page = 0;
        var y = Margin;

        void NewPage()
        {
            page++;
            y = Margin;
        }

        void NewPageIfNeeded(float height)
        {
            if (y + height > BottomLimit) NewPage();
        }

        // Một đoạn văn: ngắt dòng theo từ, giữ chữ đậm trong dòng; label (số khoản, "a)", "•") đứng ở lề trái của phần thụt treo
        void Paragraph(string text, float size, bool isBold, SKColor color, float indent = 0, string? label = null, float after = 4,
            Align align = Align.Left, float width = ContentWidth, float? labelAt = null)
        {
            var lead = size * 1.45f;
            var first = true;
            foreach (var row in Wrap(ParseRuns(text, isBold), size, width - indent))
            {
                NewPageIfNeeded(lead);
                y += lead;
                if (first && label is not null)
                    items.Add(new Text(page, Margin + (labelAt ?? indent - LevelIndent) + 2, y, label, size, isBold, color));
                var rowWidth = row.Sum(r => Measure(r, size));
                var x = Margin + indent + align switch { Align.Center => (width - indent - rowWidth) / 2, Align.Right => width - indent - rowWidth, _ => 0 };
                foreach (var run in row)
                {
                    items.Add(new Text(page, x, y, run.Value, size, run.Bold, color));
                    x += Measure(run, size);
                }
                first = false;
            }
            y += after;
        }

        // Thông báo bản demo (TH-08: ghi rõ trên PDF mẫu chưa rà soát pháp lý)
        const float boxHeight = 44;
        items.Add(new Box(page, SKRect.Create(Margin, y, ContentWidth, boxHeight), new SKColor(0xFE, 0xF2, 0xF2), Warn, 1));
        y += 4;
        Paragraph("BẢN DEMO CỦA ĐỒ ÁN — MẪU HỢP ĐỒNG CHƯA ĐƯỢC RÀ SOÁT PHÁP LÝ", 9.5f, true, Warn, 10, after: 0);
        Paragraph("Chỉ dùng để minh hoạ luồng ký số; không có giá trị pháp lý.", 9, false, Warn, 10, after: 0);
        y = Margin + boxHeight + 14;

        var body = doc.Body.Replace("\r\n", "\n");
        var fullLayout = body.Contains(SignatureMarker, StringComparison.Ordinal);
        if (!fullLayout)
        {
            Paragraph($"Số hợp đồng: {doc.ContractNo}", 10, true, Ink, after: 0);
            Paragraph($"Lập lúc: {doc.CreatedAt.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm} (giờ Việt Nam) · Mẫu {doc.TemplateVersion}", 9, false, Muted, after: 10);
        }

        var lines = body.Split('\n');
        var level = 0f;   // phần thụt của khoản đang viết, để công thức và dòng tiếp nối thụt theo
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].TrimEnd();
            var text = raw.TrimStart();
            var depth = (raw.Length - text.Length) / 2;
            if (text.Length == 0) { y += 4; level = 0; continue; }

            if (text.StartsWith('|'))
            {
                var block = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('|')) block.Add(lines[i++].Trim());
                i--;
                Table(block, level);
                continue;
            }
            if (text == "---") { if (y > Margin) NewPage(); level = 0; continue; }
            if (text == SignatureMarker) { Signatures(); level = 0; continue; }

            if (text.StartsWith("## "))
            {
                // Tiêu đề điều, phụ lục đi cùng ít nhất hai dòng nội dung, không đứng một mình cuối trang
                y += 6;
                NewPageIfNeeded(12 * 1.45f + 2 * Body * 1.45f + 2);
                Paragraph(text[3..], 12, true, Ink, after: 2);
                level = 0;
            }
            else if (text.StartsWith("### "))
            {
                y += 2;
                NewPageIfNeeded(Body * 1.45f * 3);
                Paragraph(text[4..], Body, true, Ink, after: 1);
                level = 0;
            }
            else if (text.StartsWith("# ")) { y += 4; Paragraph(text[2..], 15, true, Ink, after: 2, align: Align.Center); }
            else if (text.StartsWith("^^ ")) Paragraph(text[3..], 11, true, Ink, after: 0, align: Align.Center);
            else if (text.StartsWith("^> ")) { y += 6; Paragraph(text[3..], Body, false, Ink, after: 10, align: Align.Right); }
            else if (text.StartsWith("^ ")) Paragraph(text[2..], Body, false, Ink, after: 1, align: Align.Center);
            else if (text.StartsWith(">> ")) Formula(text[3..], level);
            else if (text.StartsWith("> ")) Paragraph(text[2..], Small, false, Muted, after: 4);
            else if (text.StartsWith("- "))
            {
                level = LevelIndent * (depth + 1);
                Paragraph(text[2..], Body, false, Ink, level, "•", 1);
            }
            else if (ListLabel().Match(text) is { Success: true } m)
            {
                level = LevelIndent * (depth + 1) + (m.Groups[1].Value.Length > 2 ? 6 : 0);
                Paragraph(text[m.Length..], Body, false, Ink, level, m.Groups[1].Value, 2, labelAt: LevelIndent * depth);
            }
            else if (depth > 0) Paragraph(text, Body, false, Ink, Math.Max(level, LevelIndent), after: 2);
            else { Paragraph(text, Body, false, Ink); level = 0; }
        }

        if (!fullLayout) LegacySignatures();
        return items;

        // ---------- công thức ----------
        void Formula(string text, float indent)
        {
            var left = Math.Max(indent, LevelIndent);
            var size = Body;
            var lead = size * 1.45f;
            var rows = Wrap(ParseRuns(text, false), size, ContentWidth - left - 16).ToList();
            var height = rows.Count * lead + 8;
            NewPageIfNeeded(height + 4);
            y += 2;
            items.Add(new Box(page, SKRect.Create(Margin + left, y, ContentWidth - left, height), FormulaFill, null));
            items.Add(new Box(page, SKRect.Create(Margin + left, y, 2.5f, height), Grid, null));
            var top = y + 2;
            foreach (var row in rows)
            {
                top += lead;
                var x = Margin + left + 10;
                foreach (var run in row)
                {
                    items.Add(new Text(page, x, top - 2, run.Value, size, run.Bold, Ink));
                    x += Measure(run, size);
                }
            }
            y += height + 4;
        }

        // ---------- bảng ----------
        void Table(List<string> block, float indent)
        {
            static List<string> Cells(string row)
            {
                var t = row.Trim();
                if (t.StartsWith('|')) t = t[1..];
                if (t.EndsWith('|')) t = t[..^1];
                return t.Split('|').Select(c => c.Trim()).ToList();
            }
            static bool IsSpec(List<string> cells) => cells.All(c => SpecCell().IsMatch(c));

            var parsed = block.Select(Cells).ToList();
            if (parsed.Count == 0) return;
            var specAt = parsed.FindIndex(IsSpec);
            var spec = specAt >= 0 ? parsed[specAt] : Enumerable.Repeat("---", parsed.Max(r => r.Count)).ToList();
            if (spec.Count == 0) return;
            // Tiêu đề = các dòng nằm giữa hai dòng quy cách (|---|), hoặc trước dòng quy cách duy nhất
            var specRows = parsed.Select((r, k) => (r, k)).Where(t => IsSpec(t.r)).Select(t => t.k).ToList();
            var header = specRows.Count >= 2 ? parsed.Skip(specRows[0] + 1).Take(specRows[1] - specRows[0] - 1).ToList()
                : specAt > 0 ? parsed.Take(specAt).ToList() : [];
            var rows = (specRows.Count >= 2 ? parsed.Skip(specRows[1] + 1) : parsed.Skip(Math.Max(specAt + 1, 0))).Where(r => !IsSpec(r)).ToList();

            var left = Margin + indent;
            var width = ContentWidth - indent;
            var weights = spec.Select(c => (float)Math.Max(1, c.Count(ch => ch == '-'))).ToList();
            var total = weights.Sum();
            var widths = weights.Select(w => width * w / total).ToList();
            var right = spec.Select(c => c.EndsWith(':')).ToList();
            const float pad = 4, size = 9.5f;
            var lead = size * 1.4f;

            y += 2;
            void Row(List<string> cells, bool isHeader)
            {
                var wrapped = new List<List<List<Run>>>();
                for (var c = 0; c < widths.Count; c++)
                {
                    var value = c < cells.Count ? cells[c] : "";
                    wrapped.Add(Wrap(ParseRuns(value, isHeader), size, widths[c] - 2 * pad).ToList());
                }
                var height = Math.Max(1, wrapped.Max(w => w.Count)) * lead + 2 * pad - 2;
                if (y + height > BottomLimit) NewPage();
                var x = left;
                for (var c = 0; c < widths.Count; c++)
                {
                    items.Add(new Box(page, SKRect.Create(x, y, widths[c], height), isHeader ? HeadFill : null, Grid));
                    var top = y + pad - 3;
                    foreach (var line in wrapped[c])
                    {
                        top += lead;
                        var lineWidth = line.Sum(r => Measure(r, size));
                        var tx = right[c] ? x + widths[c] - pad - lineWidth : x + pad;
                        foreach (var run in line)
                        {
                            items.Add(new Text(page, tx, top, run.Value, size, run.Bold, Ink));
                            tx += Measure(run, size);
                        }
                    }
                    x += widths[c];
                }
                y += height;
            }
            foreach (var h in header) Row(h, true);
            foreach (var r in rows) Row(r, false);
            y += 6;
        }

        // ---------- chữ ký ----------
        // Chữ ký số do dịch vụ ký gắn vào chính file này (TL-19). Bên nào ký trước tuỳ loại Lô nên ô ký không ghi thứ tự.
        void Signatures()
        {
            const float boxH = 64, colGap = 24;
            var col = (ContentWidth - colGap) / 2;
            NewPageIfNeeded(20 + boxH + 60);
            y += 10;
            var top = y;
            (string Who, string Slot, string Name, string Role)[] parties =
            [
                ("ĐẠI DIỆN BÊN A", "Chữ ký số của Bên A", doc.OperatorName, "Bên nuôi"),
                ("BÊN B", "Chữ ký số của Bên B", doc.InvestorName, "Nhà đầu tư"),
            ];
            var bottom = top;
            for (var k = 0; k < parties.Length; k++)
            {
                var x = Margin + k * (col + colGap);
                y = top;
                void Centered(string s, float sz, bool b, SKColor color)
                {
                    foreach (var row in Wrap(ParseRuns(s, b), sz, col))
                    {
                        y += sz * 1.45f;
                        var w = row.Sum(r => Measure(r, sz));
                        var tx = x + (col - w) / 2;
                        foreach (var run in row) { items.Add(new Text(page, tx, y, run.Value, sz, run.Bold, color)); tx += Measure(run, sz); }
                    }
                }
                Centered(parties[k].Who, Body, true, Ink);
                y += 6;
                items.Add(new Box(page, SKRect.Create(x, y, col, boxH), null, Grid, 0.8f, Dashed: true));
                var slotWidth = Measure(new Run(parties[k].Slot, false), Small);
                items.Add(new Text(page, x + (col - slotWidth) / 2, y + boxH / 2 + 3, parties[k].Slot, Small, false, Muted));
                y += boxH + 2;
                Centered(parties[k].Name, Body, true, Ink);
                Centered(parties[k].Role, Small, false, Muted);
                bottom = Math.Max(bottom, y);
            }
            y = bottom + 8;
            Paragraph("Thời điểm ký của mỗi Bên ghi trong chữ ký số. CrabShare điều phối việc ký, không ký thay và không là một bên của Hợp đồng.",
                Small, false, Muted, align: Align.Center);
        }

        void LegacySignatures()
        {
            y += 14;
            NewPageIfNeeded(90);
            Paragraph("Chữ ký của các bên", 12, true, Ink, after: 2);
            Paragraph($"Bên A — {doc.OperatorName}: ký số thứ nhất.", Body, false, Ink, after: 0);
            Paragraph($"Bên B — {doc.InvestorName}: ký số thứ hai, trên đúng file Bên A đã ký.", Body, false, Ink, after: 4);
            Paragraph("CrabShare chỉ điều phối việc ký, không ký thay và không là một bên của hợp đồng. Bản đủ hai chữ ký được lưu nguyên vẹn trên nền tảng.",
                Small, false, Muted);
        }
    }

    private float Measure(Run run, float size)
    {
        using var font = new SKFont(run.Bold ? bold : regular, size);
        return font.MeasureText(run.Value);
    }

    /// <summary>Tách <c>**đậm**</c> thành các đoạn; mỗi đoạn là một từ hoặc một dấu cách, để ngắt dòng theo từ.</summary>
    private static List<Run> ParseRuns(string text, bool baseBold)
    {
        var words = new List<Run>();
        var parts = text.Normalize(NormalizationForm.FormC).Split("**");
        for (var p = 0; p < parts.Length; p++)
        {
            var isBold = baseBold || p % 2 == 1;
            var segment = parts[p];
            var start = 0;
            for (var k = 0; k <= segment.Length; k++)
            {
                if (k < segment.Length && segment[k] != ' ') continue;
                if (k > start) words.Add(new Run(segment[start..k], isBold));
                if (k < segment.Length) words.Add(new Run(" ", isBold));
                start = k + 1;
            }
        }
        return words;
    }

    /// <summary>Ngắt dòng theo từ cho vừa độ rộng; từ quá dài thì cắt theo ký tự. Trả về các dòng, mỗi dòng là các đoạn đã gộp cùng kiểu.</summary>
    private IEnumerable<List<Run>> Wrap(List<Run> words, float size, float width)
    {
        var line = new List<Run>();
        var lineWidth = 0f;
        foreach (var word in words)
        {
            if (word.Value == " ")
            {
                if (line.Count > 0) { line.Add(word); lineWidth += Measure(word, size); }
                continue;
            }
            var w = Measure(word, size);
            if (lineWidth + w <= width) { line.Add(word); lineWidth += w; continue; }
            if (line.Count > 0) { yield return Merge(line); line = []; lineWidth = 0; }
            var rest = word.Value;
            while (rest.Length > 1 && Measure(word with { Value = rest }, size) > width)
            {
                var cut = rest.Length - 1;
                while (cut > 1 && Measure(word with { Value = rest[..cut] }, size) > width) cut--;
                yield return [word with { Value = rest[..cut] }];
                rest = rest[cut..];
            }
            line.Add(word with { Value = rest });
            lineWidth = Measure(word with { Value = rest }, size);
        }
        if (line.Count > 0) yield return Merge(line);

        static List<Run> Merge(List<Run> runs)
        {
            while (runs.Count > 0 && runs[^1].Value == " ") runs.RemoveAt(runs.Count - 1);
            var merged = new List<Run>();
            foreach (var r in runs)
                if (merged.Count > 0 && merged[^1].Bold == r.Bold) merged[^1] = merged[^1] with { Value = merged[^1].Value + r.Value };
                else merged.Add(r);
            return merged;
        }
    }

    [GeneratedRegex(@"^(\d{1,2}\.|[a-zđ]\))\s")]
    private static partial Regex ListLabel();

    [GeneratedRegex(@"^:?-+:?$")]
    private static partial Regex SpecCell();

    private static SKTypeface Load(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Reference", "Fonts", file);
        return SKTypeface.FromFile(path) ?? throw new FileNotFoundException("Thiếu font dựng PDF hợp đồng.", path);
    }
}

/// <param name="Body">Nội dung mẫu Markdown đã điền dữ liệu.</param>
public sealed record ContractDocument(
    string ContractNo, string TemplateVersion, string TemplateHash, DateTimeOffset CreatedAt,
    string OperatorName, string InvestorName, string Body);
