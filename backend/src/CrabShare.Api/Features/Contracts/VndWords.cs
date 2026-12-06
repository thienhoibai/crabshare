namespace CrabShare.Api.Features.Contracts;

/// <summary>Đọc số tiền thành chữ tiếng Việt cho hợp đồng, ví dụ 5.000.000 → "Năm triệu đồng", 1.050.000 → "Một triệu không trăm năm mươi nghìn đồng".</summary>
public static class VndWords
{
    private static readonly string[] Digits = ["không", "một", "hai", "ba", "bốn", "năm", "sáu", "bảy", "tám", "chín"];
    private static readonly string[] Groups = ["", "nghìn", "triệu", "tỷ", "nghìn tỷ", "triệu tỷ"];

    public static string Read(long amount)
    {
        if (amount == 0) return "Không đồng";
        var negative = amount < 0;
        var n = (ulong)Math.Abs(amount);
        var groups = new List<int>();
        while (n > 0) { groups.Add((int)(n % 1000)); n /= 1000; }

        var words = new List<string>();
        var leading = true;
        for (var g = groups.Count - 1; g >= 0; g--)
        {
            if (groups[g] == 0) continue;
            words.Add(Triple(groups[g], full: !leading));
            if (Groups[g].Length > 0) words.Add(Groups[g]);
            leading = false;
        }
        var text = string.Join(" ", words.Where(w => w.Length > 0));
        text = char.ToUpperInvariant(text[0]) + text[1..] + " đồng";
        return negative ? "Âm " + char.ToLowerInvariant(text[0]) + text[1..] : text;
    }

    /// <summary>Đọc một nhóm ba chữ số; <paramref name="full"/> = nhóm không đứng đầu nên đọc cả "không trăm", "linh".</summary>
    private static string Triple(int n, bool full)
    {
        int h = n / 100, t = n / 10 % 10, u = n % 10;
        var parts = new List<string>();
        if (h > 0 || full) parts.Add($"{Digits[h]} trăm");
        if (t == 0)
        {
            if (u > 0)
            {
                if (h > 0 || full) parts.Add("linh");
                parts.Add(Digits[u]);
            }
        }
        else if (t == 1)
        {
            parts.Add("mười");
            if (u == 5) parts.Add("lăm");
            else if (u > 0) parts.Add(Digits[u]);
        }
        else
        {
            parts.Add($"{Digits[t]} mươi");
            if (u == 1) parts.Add("mốt");
            else if (u == 4) parts.Add("tư");
            else if (u == 5) parts.Add("lăm");
            else if (u > 0) parts.Add(Digits[u]);
        }
        return string.Join(" ", parts);
    }
}
