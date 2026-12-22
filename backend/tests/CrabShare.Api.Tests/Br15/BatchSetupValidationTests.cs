using CrabShare.Api.Common;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Tests.Br15;

public sealed class BatchSetupValidationTests
{
    private static readonly IReadOnlyList<GradeRule> FatteningRules =
    [
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 250m, UpperBound = 300m, ResultLabel = "M", Boundary = "LowerInclusive" },
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 300m, UpperBound = 350m, ResultLabel = "L", Boundary = "LowerInclusive" },
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 350m, UpperBound = 400m, ResultLabel = "XL", Boundary = "LowerInclusive" },
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 400m, UpperBound = null, ResultLabel = "XXL", Boundary = "LowerInclusive" },
    ];

    private static readonly IReadOnlyList<GradeRule> RoeRules =
    [
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 200m, UpperBound = 250m, ResultLabel = "M", Boundary = "LowerInclusive" },
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 250m, UpperBound = 350m, ResultLabel = "L", Boundary = "LowerInclusive" },
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 350m, UpperBound = 400m, ResultLabel = "XL", Boundary = "LowerInclusive" },
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 400m, UpperBound = null, ResultLabel = "XXL", Boundary = "LowerInclusive" },
    ];

    private static readonly IReadOnlyList<GradeRule> YoungFemaleRules =
    [
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 125m, UpperBound = 150m, ResultLabel = "M", Boundary = "LowerInclusive" },
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 150m, UpperBound = 200m, ResultLabel = "L", Boundary = "LowerInclusive" },
        new() { RuleKind = "Size", Metric = "WeightG", LowerBound = 200m, UpperBound = null, ResultLabel = "XL", Boundary = "LowerInclusive" },
    ];

    [Theory]
    [InlineData("0912345678", "0912345678")]
    [InlineData("0912 345 678", "0912345678")]
    [InlineData("+84 912.345-678", "0912345678")]
    [InlineData("84387654321", "0387654321")]
    [InlineData("02903812345", "02903812345")]
    [InlineData("02838234567", "02838234567")]
    public void TryNormalizeVietnam_accepts_valid_mobile_and_landline_numbers(string raw, string expected)
    {
        Assert.True(PhoneNumbers.TryNormalizeVietnam(raw, out var normalized));
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1234567890")]
    [InlineData("0123456789")]
    [InlineData("091234567")]
    [InlineData("09123456789")]
    [InlineData("0000000000")]
    [InlineData("0912abc678")]
    public void TryNormalizeVietnam_rejects_invalid_phone_numbers(string raw)
    {
        Assert.False(PhoneNumbers.TryNormalizeVietnam(raw, out _));
    }

    [Fact]
    public void ValidateModePCostItems_rejects_expenses_below_1000_vnd()
    {
        var batch = new Batch { BatchMode = "P", HasHolding = true, SeedQuantity = 40, CycleDays = 25 };
        var lowFeed = new List<CostItemRequest>
        {
            new() { Category = "Seed", Description = "Cua đầu vào", Quantity = 9m, Unit = "kg", UnitPrice = 320_000L, CostBearer = "Batch" },
            new() { Category = "Feed", Description = "Thức ăn cả vụ", Quantity = 1m, Unit = "vụ", UnitPrice = 1L, CostBearer = "Batch" },
            new() { Category = "Utilities", Description = "Điện nước RAS", Quantity = 1m, Unit = "vụ", UnitPrice = 1_000_000L, CostBearer = "Batch" },
        };
        var exFeed = Assert.Throws<BusinessRuleException>(() => BatchService.ValidateModePCostItems(batch, lowFeed));
        Assert.Equal("batch.cost_amount_too_low", exFeed.Code);

        var lowUtilities = new List<CostItemRequest>
        {
            new() { Category = "Seed", Description = "Cua đầu vào", Quantity = 9m, Unit = "kg", UnitPrice = 320_000L, CostBearer = "Batch" },
            new() { Category = "Feed", Description = "Thức ăn cả vụ", Quantity = 1m, Unit = "vụ", UnitPrice = 400_000L, CostBearer = "Batch" },
            new() { Category = "Utilities", Description = "Điện nước RAS", Quantity = 1m, Unit = "vụ", UnitPrice = 999L, CostBearer = "Batch" },
        };
        var exUtil = Assert.Throws<BusinessRuleException>(() => BatchService.ValidateModePCostItems(batch, lowUtilities));
        Assert.Equal("batch.cost_amount_too_low", exUtil.Code);

        var atFloor = new List<CostItemRequest>
        {
            new() { Category = "Seed", Description = "Cua đầu vào", Quantity = 9m, Unit = "kg", UnitPrice = 320_000L, CostBearer = "Batch" },
            new() { Category = "Feed", Description = "Thức ăn cả vụ", Quantity = 1m, Unit = "vụ", UnitPrice = 1_000L, CostBearer = "Batch" },
            new() { Category = "Utilities", Description = "Điện nước RAS", Quantity = 1m, Unit = "vụ", UnitPrice = 1_000L, CostBearer = "Batch" },
        };
        BatchService.ValidateModePCostItems(batch, atFloor);
    }

    [Fact]
    public void ValidateOfferSizesAgainstInputWeight_blocks_smaller_sizes_and_allows_growth_sizes()
    {
        // Cua thịt đầu vào 350–450g (avg 400g): không thể bán M (<300g), L (<350g) hay XL (350–<400g); XXL (>=400g) hợp lệ.
        var exM = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateOfferSizesAgainstInputWeight(400m, [("M", "Cua thịt · Size M")], FatteningRules));
        Assert.Equal("batch.offer_smaller_than_input", exM.Code);

        var exL = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateOfferSizesAgainstInputWeight(400m, [("L", "Cua thịt · Size L")], FatteningRules));
        Assert.Equal("batch.offer_smaller_than_input", exL.Code);

        var exXL = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateOfferSizesAgainstInputWeight(400m, [("XL", "Cua thịt · Size XL")], FatteningRules));
        Assert.Equal("batch.offer_smaller_than_input", exXL.Code);

        BatchService.ValidateOfferSizesAgainstInputWeight(400m, [("XXL", "Cua thịt · Size XXL")], FatteningRules);

        // Cua thịt đầu vào 300–350g (minG 300g): không thể bán M (250–<300g); L, XL, XXL hợp lệ.
        var exFatM300 = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateOfferSizesAgainstInputWeight(300m, [("M", "Cua thịt · Size M")], FatteningRules));
        Assert.Equal("batch.offer_smaller_than_input", exFatM300.Code);
        BatchService.ValidateOfferSizesAgainstInputWeight(300m, [("L", "L"), ("XL", "XL"), ("XXL", "XXL")], FatteningRules);

        // Cua thịt đầu vào 250–300g (minG 250g): bán được M (250–<300g), L, XL, XXL.
        BatchService.ValidateOfferSizesAgainstInputWeight(250m, [("M", "M"), ("L", "L"), ("XL", "XL"), ("XXL", "XXL")], FatteningRules);

        // Cua thịt đầu vào 200–250g (minG 200g): bán được M, L, XL.
        BatchService.ValidateOfferSizesAgainstInputWeight(200m, [("M", "M"), ("L", "L"), ("XL", "XL")], FatteningRules);

        // Cua gạch đầu vào 250–300g (minG 250g): M (<250g) bị chặn, L, XL & XXL hợp lệ.
        var exRoeM = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateOfferSizesAgainstInputWeight(250m, [("M", "Cua gạch · Size M")], RoeRules));
        Assert.Equal("batch.offer_smaller_than_input", exRoeM.Code);
        BatchService.ValidateOfferSizesAgainstInputWeight(250m, [("L", "L"), ("XL", "XL"), ("XXL", "XXL")], RoeRules);

        // Cua cốm đầu vào 150–200g (minG 150g): M (<150g) bị chặn; 125–150g (minG 125g): M, L, XL hợp lệ.
        var exYfcM = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateOfferSizesAgainstInputWeight(150m, [("M", "Cua cốm · Size M")], YoungFemaleRules));
        Assert.Equal("batch.offer_smaller_than_input", exYfcM.Code);
        BatchService.ValidateOfferSizesAgainstInputWeight(125m, [("M", "M"), ("L", "L"), ("XL", "XL")], YoungFemaleRules);
    }

    [Fact]
    public void MinModePPlannedQuantity_is_ten_crabs()
    {
        Assert.Equal(10, BatchService.MinModePPlannedQuantity);
    }

    [Fact]
    public void ValidateModePFundingDeadline_accepts_future_window_and_rejects_past_or_too_far()
    {
        var now = new DateTimeOffset(2026, 12, 16, 7, 0, 0, TimeSpan.Zero); // 14:00 ngày 16/12/2026 (UTC+7)
        BatchService.ValidateModePFundingDeadline(null, now);
        BatchService.ValidateModePFundingDeadline(now.AddDays(BatchService.MinModePFundingWindowDays), now);
        BatchService.ValidateModePFundingDeadline(now.AddDays(7), now);
        BatchService.ValidateModePFundingDeadline(now.AddDays(BatchService.MaxModePFundingWindowDays), now);

        var exSameDay = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateModePFundingDeadline(new DateTimeOffset(2026, 12, 16, 23, 59, 0, TimeSpan.FromHours(7)), now));
        Assert.Equal("batch.invalid_funding_deadline", exSameDay.Code);

        var exPast = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateModePFundingDeadline(now.AddMinutes(-1), now));
        Assert.Equal("batch.invalid_funding_deadline", exPast.Code);

        var exFar = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidateModePFundingDeadline(now.AddDays(BatchService.MaxModePFundingWindowDays + 1), now));
        Assert.Equal("batch.invalid_funding_deadline", exFar.Code);
    }

    [Fact]
    public void ValidatePlannedSupplierInput_normalizes_valid_input_and_rejects_invalid_values()
    {
        var (name, phone) = BatchService.ValidatePlannedSupplierInput("  Vựa   cua Rạch Gốc  ", "+84 912 345 678");
        Assert.Equal("Vựa cua Rạch Gốc", name);
        Assert.Equal("0912345678", phone);

        var exShort = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidatePlannedSupplierInput("A", "0912345678"));
        Assert.Equal("batch.invalid_supplier_name", exShort.Code);

        var exDigits = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidatePlannedSupplierInput("12345", "0912345678"));
        Assert.Equal("batch.invalid_supplier_name", exDigits.Code);

        var exPhone = Assert.Throws<BusinessRuleException>(() =>
            BatchService.ValidatePlannedSupplierInput("Vựa cua Năm Căn", "0123456789"));
        Assert.Equal("batch.invalid_supplier_phone", exPhone.Code);
    }
}
