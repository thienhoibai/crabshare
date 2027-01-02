using System.Numerics;
using CrabShare.SettlementEngine;
using FsCheck;
using FsCheck.Fluent;
using FsCheck.Xunit;

namespace CrabShare.SettlementEngine.Tests;

/// <summary>
/// Ví dụ cách viết test cho quyết toán: một test thường (ví dụ cụ thể) và vài test thuộc tính (FsCheck sinh hàng trăm bộ số).
/// Phần nghiên cứu TSK-12 mở rộng thư mục này với đầy đủ bất biến và quan hệ metamorphic.
/// </summary>
public class LargestRemainderAllocatorTests
{
    [Fact]
    public void Chia_100_cho_3_nguoi_bang_nhau_tong_van_dung_100()
    {
        var shares = LargestRemainderAllocator.Allocate(100, [("A", 1L), ("B", 1L), ("C", 1L)]);

        Assert.Equal(100, shares.Sum(s => s.Amount));
        Assert.Equal([34L, 33L, 33L], shares.Select(s => s.Amount)); // hoà phần lẻ: mã nhỏ hơn (A) được trước
    }

    // Bất biến bảo toàn: tổng các phần luôn bằng số tiền đem chia, kể cả khi âm
    [Property(MaxTest = 1000)]
    public Property Tong_cac_phan_bang_tong_dem_chia(long total, NonEmptyArray<PositiveInt> rawWeights)
    {
        var weights = rawWeights.Get.Select((w, i) => (i, (long)w.Get)).ToList();
        var shares = LargestRemainderAllocator.Allocate(total % 10_000_000_000, weights);
        return (shares.Sum(s => s.Amount) == total % 10_000_000_000).ToProperty();
    }

    // Không ai lệch quá 1 đồng so với phần chính xác theo tỷ lệ
    [Property(MaxTest = 1000)]
    public Property Moi_phan_lech_khong_qua_1_dong(PositiveInt total, NonEmptyArray<PositiveInt> rawWeights)
    {
        var weights = rawWeights.Get.Select((w, i) => (i, (long)w.Get)).ToList();
        var sum = weights.Sum(w => (decimal)w.Item2);
        var shares = LargestRemainderAllocator.Allocate(total.Get, weights);
        return shares.Select((s, i) => Math.Abs(s.Amount - total.Get * weights[i].Item2 / sum) < 1m).All(x => x).ToProperty();
    }

    // Metamorphic: đổi thứ tự danh sách nhà đầu tư không làm đổi số tiền của từng người
    [Property(MaxTest = 1000)]
    public Property Doi_thu_tu_nguoi_nhan_khong_doi_ket_qua(PositiveInt total, NonEmptyArray<PositiveInt> rawWeights)
    {
        var weights = rawWeights.Get.Select((w, i) => (i, (long)w.Get)).ToList();
        var a = LargestRemainderAllocator.Allocate(total.Get, weights).ToDictionary(s => s.Key, s => s.Amount);
        var b = LargestRemainderAllocator.Allocate(total.Get, weights.AsEnumerable().Reverse().ToList()).ToDictionary(s => s.Key, s => s.Amount);
        return a.All(kv => b[kv.Key] == kv.Value).ToProperty();
    }

    // 228 và 109 cùng dư 340/578 nhưng phần nguyên khác số chữ số: so bằng decimal thì bị lệch ở chữ số cuối
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Hoa_phan_le_khac_do_dai_phan_nguyen_thi_von_lon_hon_duoc_truoc(int sign)
    {
        var shares = LargestRemainderAllocator.Allocate(sign * 3434L, [(1, 228L), (2, 109L), (3, 241L)]);

        Assert.Equal([sign * 1355L, sign * 647L, sign * 1432L], shares.Select(s => s.Amount));
    }

    // Tiền × vốn vượt quá long (khoảng 9,2 tỷ tỷ) vẫn phải chia đúng
    [Fact]
    public void Tien_va_von_lon_khong_bi_tran_so()
    {
        var shares = LargestRemainderAllocator.Allocate(
            900_000_000_000_001L, [(1, 500_000_000_000L), (2, 500_000_000_000L)]);

        Assert.Equal([450_000_000_000_001L, 450_000_000_000_000L], shares.Select(s => s.Amount));
    }

    // Đối chiếu từng người với phép chia số nguyên chính xác; vốn nhỏ để hay gặp trường hợp hoà phần lẻ
    [Property(MaxTest = 2000)]
    public Property Tung_nguoi_khop_phep_chia_so_nguyen_chinh_xac(PositiveInt total, NonEmptyArray<PositiveInt> rawWeights)
    {
        var weights = rawWeights.Get.Select((w, i) => (Key: i, Weight: (long)w.Get)).ToList();
        var money = total.Get * 997L;
        BigInteger sum = weights.Sum(w => w.Weight);
        var expected = weights.ToDictionary(w => w.Key, w => (long)(money * (BigInteger)w.Weight / sum));
        var leftover = (int)(money - expected.Values.Sum());
        foreach (var w in weights
            .OrderByDescending(w => money * (BigInteger)w.Weight % sum)
            .ThenByDescending(w => w.Weight).ThenBy(w => w.Key).Take(leftover))
            expected[w.Key]++;

        return LargestRemainderAllocator.Allocate(money, weights.Select(w => (w.Key, w.Weight)).ToList())
            .All(s => s.Amount == expected[s.Key]).ToProperty();
    }
}
