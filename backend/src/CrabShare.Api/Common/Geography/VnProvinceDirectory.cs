namespace CrabShare.Api.Common.Geography;

public sealed record VnProvinceInfo(string Code, string Name);

/// <summary>
/// Danh mục 34 tỉnh/thành phố hiện hành (khớp web/public/vn-admin-2026-12-01.json)
/// và ánh xạ các tên tỉnh cũ trước sáp nhập (Nghị quyết 202/2025/QH15) về tỉnh hiện hành.
/// </summary>
public static class VnProvinceDirectory
{
    public static readonly IReadOnlyList<VnProvinceInfo> All =
    [
        new("1", "Thành phố Hà Nội"),
        new("4", "Tỉnh Cao Bằng"),
        new("8", "Tỉnh Tuyên Quang"),
        new("11", "Tỉnh Điện Biên"),
        new("12", "Tỉnh Lai Châu"),
        new("14", "Tỉnh Sơn La"),
        new("15", "Tỉnh Lào Cai"),
        new("19", "Tỉnh Thái Nguyên"),
        new("20", "Tỉnh Lạng Sơn"),
        new("22", "Tỉnh Quảng Ninh"),
        new("24", "Tỉnh Bắc Ninh"),
        new("25", "Tỉnh Phú Thọ"),
        new("31", "Thành phố Hải Phòng"),
        new("33", "Tỉnh Hưng Yên"),
        new("37", "Tỉnh Ninh Bình"),
        new("38", "Tỉnh Thanh Hóa"),
        new("40", "Tỉnh Nghệ An"),
        new("42", "Tỉnh Hà Tĩnh"),
        new("44", "Tỉnh Quảng Trị"),
        new("46", "Thành phố Huế"),
        new("48", "Thành phố Đà Nẵng"),
        new("51", "Tỉnh Quảng Ngãi"),
        new("52", "Tỉnh Gia Lai"),
        new("56", "Tỉnh Khánh Hòa"),
        new("66", "Tỉnh Đắk Lắk"),
        new("68", "Tỉnh Lâm Đồng"),
        new("75", "Thành phố Đồng Nai"),
        new("79", "Thành phố Hồ Chí Minh"),
        new("80", "Tỉnh Tây Ninh"),
        new("82", "Tỉnh Đồng Tháp"),
        new("86", "Tỉnh Vĩnh Long"),
        new("91", "Tỉnh An Giang"),
        new("92", "Thành phố Cần Thơ"),
        new("96", "Tỉnh Cà Mau"),
    ];

    private static readonly Dictionary<string, VnProvinceInfo> ByCode = All.ToDictionary(p => p.Code, StringComparer.Ordinal);
    private static readonly Dictionary<string, VnProvinceInfo> ByKey = BuildLookup();

    private static Dictionary<string, VnProvinceInfo> BuildLookup()
    {
        var map = new Dictionary<string, VnProvinceInfo>(StringComparer.OrdinalIgnoreCase);

        static void Register(Dictionary<string, VnProvinceInfo> dict, string key, VnProvinceInfo info)
        {
            var normalized = FoldKey(key);
            if (!string.IsNullOrEmpty(normalized))
                dict.TryAdd(normalized, info);
        }

        foreach (var p in All)
        {
            Register(map, p.Code, p);
            Register(map, p.Name, p);
            Register(map, StripPrefix(p.Name), p);
        }

        var legacy = new (string CanonicalName, string[] FormerNames)[]
        {
            ("Tỉnh An Giang", ["Kiên Giang"]),
            ("Tỉnh Bắc Ninh", ["Bắc Giang"]),
            ("Tỉnh Cà Mau", ["Bạc Liêu"]),
            ("Tỉnh Đắk Lắk", ["Phú Yên"]),
            ("Tỉnh Đồng Tháp", ["Tiền Giang"]),
            ("Tỉnh Gia Lai", ["Bình Định"]),
            ("Tỉnh Hưng Yên", ["Thái Bình"]),
            ("Tỉnh Khánh Hòa", ["Ninh Thuận"]),
            ("Tỉnh Lâm Đồng", ["Bình Thuận", "Đắk Nông"]),
            ("Tỉnh Lào Cai", ["Yên Bái"]),
            ("Tỉnh Ninh Bình", ["Hà Nam", "Nam Định"]),
            ("Tỉnh Phú Thọ", ["Hòa Bình", "Vĩnh Phúc"]),
            ("Tỉnh Quảng Ngãi", ["Kon Tum"]),
            ("Tỉnh Quảng Trị", ["Quảng Bình"]),
            ("Tỉnh Tây Ninh", ["Long An"]),
            ("Tỉnh Thái Nguyên", ["Bắc Kạn"]),
            ("Tỉnh Tuyên Quang", ["Hà Giang"]),
            ("Tỉnh Vĩnh Long", ["Bến Tre", "Trà Vinh"]),
            ("Thành phố Cần Thơ", ["Hậu Giang", "Sóc Trăng"]),
            ("Thành phố Đà Nẵng", ["Quảng Nam"]),
            ("Thành phố Đồng Nai", ["Bình Phước", "Đồng Nai"]),
            ("Thành phố Hải Phòng", ["Hải Dương"]),
            ("Thành phố Hồ Chí Minh", ["Bà Rịa - Vũng Tàu", "Bà Rịa – Vũng Tàu", "Bình Dương", "TP.HCM", "TP HCM", "TPHCM"]),
            ("Thành phố Huế", ["Thừa Thiên Huế", "Thừa Thiên - Huế"]),
        };

        var byName = All.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var (canonical, formers) in legacy)
        {
            if (!byName.TryGetValue(canonical, out var info)) continue;
            foreach (var former in formers)
            {
                Register(map, former, info);
                Register(map, $"Tỉnh {former}", info);
                Register(map, $"Thành phố {former}", info);
                Register(map, $"TP. {former}", info);
                Register(map, $"TP {former}", info);
            }
        }

        return map;
    }

    public static VnProvinceInfo? TryNormalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (ByCode.TryGetValue(trimmed, out var byCode))
            return byCode;

        var key = FoldKey(trimmed);
        if (ByKey.TryGetValue(key, out var exact))
            return exact;

        var stripped = FoldKey(StripPrefix(trimmed));
        return ByKey.GetValueOrDefault(stripped);
    }

    private static string StripPrefix(string text)
    {
        var t = text.Trim();
        foreach (var prefix in new[] { "Thành phố ", "thành phố ", "Tỉnh ", "tỉnh ", "TP. ", "TP ", "tp. ", "tp " })
        {
            if (t.StartsWith(prefix, StringComparison.Ordinal))
                return t[prefix.Length..].Trim();
        }
        return t;
    }

    private static string FoldKey(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var decomposed = text.Trim().ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var chars = new char[decomposed.Length];
        var len = 0;
        var prevSpace = false;
        foreach (var ch in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark)
                continue;
            var mapped = ch switch
            {
                'đ' => 'd',
                '–' or '—' => '-',
                _ when char.IsWhiteSpace(ch) => ' ',
                _ => ch,
            };
            if (mapped == ' ')
            {
                if (prevSpace || len == 0) continue;
                prevSpace = true;
            }
            else
            {
                prevSpace = false;
            }
            chars[len++] = mapped;
        }
        while (len > 0 && chars[len - 1] == ' ') len--;
        return new string(chars, 0, len);
    }
}
