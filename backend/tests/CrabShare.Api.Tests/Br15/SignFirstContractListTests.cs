using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Danh sách hợp đồng theo trang chia nhóm ở máy chủ. Lô mới (có funding_policy_version) theo thứ tự nhà đầu tư ký, chuyển tiền, người nuôi ký;
/// Lô cũ thì bên nào chưa ký cũng ký được ngay.
/// </summary>
[Trait("Category", "Database")]
public sealed class SignFirstContractListTests(ListFixture f) : IClassFixture<ListFixture>
{
    private const string Me = "AwaitingMe", Other = "AwaitingOther", Done = "Done";

    /// <summary>Khoản góp đứng sau hợp đồng: còn giữ chỗ hay đã hết giờ, tiền đã về hay chưa.</summary>
    public enum Money { HeldUnpaid, HeldPaid, LapsedUnpaid, LapsedPaid, Confirmed }

    /// <param name="Investor">Nhóm khi nhà đầu tư xem; null là không thuộc nhóm nào.</param>
    /// <param name="Operator">Nhóm khi người nuôi xem.</param>
    private sealed record State(string Status, Money Money, bool Scan, string? Investor, string? Operator);

    private static readonly State[] NewBatch =
    [
        new("Draft", Money.HeldUnpaid, false, Me, Other),
        new("Draft", Money.HeldPaid, false, Me, Other), // bản quét bị trả lại sau khi tiền đã về
        new("Draft", Money.LapsedUnpaid, false, Other, Other), // hết giờ giữ chỗ, job sắp huỷ: không ai còn việc để làm
        new("InvestorSigned", Money.HeldUnpaid, false, Me, Other), // còn phải chuyển khoản
        new("InvestorSigned", Money.HeldPaid, false, Other, Me),
        new("InvestorSigned", Money.LapsedUnpaid, false, Other, Other),
        new("InvestorSigned", Money.LapsedPaid, false, Other, Other),
        new("OperatorSigned", Money.HeldPaid, false, Me, Other),
        // Bản ký tay đang chờ Admin đối chiếu: cả hai bên cùng chờ
        new("Draft", Money.HeldUnpaid, true, Other, Other),
        new("InvestorSigned", Money.HeldUnpaid, true, Other, Other),
        new("InvestorSigned", Money.HeldPaid, true, Other, Other),
        new("OperatorSigned", Money.HeldPaid, true, Other, Other),
        new("FullySigned", Money.HeldUnpaid, true, Done, Done), // Admin đã nhận bản giấy, tiền chưa về
        new("FullySigned", Money.Confirmed, false, Done, Done),
        new("Void", Money.LapsedUnpaid, false, null, null),
    ];

    private static readonly State[] OldBatch =
    [
        new("Draft", Money.HeldUnpaid, false, Me, Me),
        new("Draft", Money.HeldPaid, false, Me, Me),
        new("Draft", Money.LapsedUnpaid, false, Me, Me),
        new("InvestorSigned", Money.HeldUnpaid, false, Other, Me),
        new("InvestorSigned", Money.HeldPaid, false, Other, Me),
        new("InvestorSigned", Money.LapsedUnpaid, false, Other, Me),
        new("OperatorSigned", Money.HeldUnpaid, false, Me, Other),
        new("OperatorSigned", Money.HeldPaid, false, Me, Other),
        new("Draft", Money.HeldUnpaid, true, null, null),
        new("InvestorSigned", Money.HeldUnpaid, true, Other, null),
        new("OperatorSigned", Money.HeldUnpaid, true, null, Other),
        new("FullySigned", Money.HeldUnpaid, false, Done, Done),
        new("FullySigned", Money.Confirmed, false, Done, Done),
        new("Void", Money.LapsedUnpaid, false, null, null),
    ];

    private async Task<InvestmentContract> ContractAsync(long batchId, long investorId, State state)
    {
        var now = DateTimeOffset.UtcNow;
        var contribution = new Contribution
        {
            BatchId = batchId, InvestorId = investorId, Amount = 1_000_000, Status = state.Money == Money.Confirmed ? "Confirmed" : "Reserved",
            ReservedAt = now, ExpiresAt = state.Money is Money.LapsedUnpaid or Money.LapsedPaid ? now.AddMinutes(-1) : now.AddHours(1),
            PaidAt = state.Money is Money.HeldPaid or Money.LapsedPaid or Money.Confirmed ? now : null, CreatedAt = now, UpdatedAt = now,
        };
        await f.SaveAsync(contribution);
        var contract = new InvestmentContract
        {
            ContractNo = f.Token("HD"), ContributionId = contribution.ContributionId, DraftHash = new string('0', 64), Status = state.Status,
            SigningMethod = state.Scan ? "OfflineUpload" : "DigitalSignature", FinalHash = state.Scan ? new string('1', 64) : null, CreatedAt = now, UpdatedAt = now,
        };
        await f.SaveAsync(contract);
        return contract;
    }

    private Task<Batch> NewBatchAsync(long operatorId) => f.BatchAsync(operatorId, "Funding", edit: b => { b.FundingPolicyVersion = 1; b.MaxInvestorContribution = 4_000_000; });

    private static int Int(JsonElement e, string name) => e.GetProperty(name).GetInt32();

    /// <summary>Nhóm và dấu "chờ tiền về" của từng dòng trong một danh sách, theo số hợp đồng.</summary>
    private static List<string> Rows(IEnumerable<JsonElement> items)
        => [.. items.Select(c => Row(c.GetProperty("contractNo").GetString()!, c.GetProperty("group").GetString(), c.GetProperty("awaitingPayment").GetBoolean())).Order()];

    private static string Row(string no, string? group, bool awaitingPayment) => $"{no} {group ?? "-"} {awaitingPayment}";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Every_contract_is_in_the_right_group_for_both_sides_and_the_counters_add_up(bool legacy)
    {
        var farmer = await f.CreateFarmerAsync(1);
        var batch = legacy ? await f.BatchAsync(farmer.OperatorId, "Funding") : await NewBatchAsync(farmer.OperatorId);
        var investorId = await f.CreateUserAsync("Nhà đầu tư", Roles.Investor);
        var states = legacy ? OldBatch : NewBatch;
        var numbers = new Dictionary<string, State>();
        foreach (var state in states) numbers[(await ContractAsync(batch.BatchId, investorId, state)).ContractNo] = state;
        using var farm = farmer.Client(f);
        using var investor = f.Client(investorId, Roles.Investor);

        foreach (var (client, path, groupOf) in new (HttpClient, string, Func<State, string?>)[]
                 { (farm, "/api/operator/contracts/paged", s => s.Operator), (investor, "/api/me/contracts/paged", s => s.Investor) })
        {
            var all = await ListFixture.GetAsync(client, path + "?pageSize=100");
            Assert.Equal(states.Length, Int(all, "total"));
            foreach (var group in new[] { Me, Other, Done })
            {
                var expected = numbers.Where(n => groupOf(n.Value) == group).Select(n => $"{n.Key} {n.Value}").Order().ToList();
                var page = await ListFixture.GetAsync(client, $"{path}?pageSize=100&group={group}");
                Assert.Equal(expected, ListFixture.Values(page, "contractNo").Select(no => $"{no} {numbers[no]}").Order());
                Assert.Equal(expected.Count, Int(page, "total"));
            }
            Assert.Equal(states.Count(s => groupOf(s) == Me), Int(all, "awaitingMe"));
            Assert.Equal(states.Count(s => groupOf(s) == Other), Int(all, "awaitingOther"));
            Assert.Equal(states.Length, all.GetProperty("statuses").EnumerateArray().Sum(s => Int(s, "count")));
            // Tìm kiếm chạy bên trong nhóm, không đổi nhóm và không đổi số của tab.
            var mine = numbers.First(n => groupOf(n.Value) == Me).Key;
            Assert.Equal([mine], ListFixture.Values(await ListFixture.GetAsync(client, $"{path}?group={Me}&q={mine}"), "contractNo"));
            var elsewhere = await ListFixture.GetAsync(client, $"{path}?group={Other}&q={mine}");
            Assert.Equal(0, Int(elsewhere, "total"));
            Assert.Equal(Int(all, "awaitingMe"), Int(elsewhere, "awaitingMe"));

            // Từng dòng ghi đúng nhóm mà bộ lọc dùng, ở cả bản không phân trang.
            var rows = numbers.Select(n => Row(n.Key, groupOf(n.Value), AwaitsMoney(n.Value))).Order().ToList();
            Assert.Equal(rows, Rows(all.GetProperty("items").EnumerateArray()));
            Assert.Equal(rows, Rows((await ListFixture.GetAsync(client, path[..^"/paged".Length])).EnumerateArray()));
        }

        // Quản trị không phải một bên nên không có nhóm.
        using var admin = f.Client(f.AdminId, Roles.PlatformAdmin);
        var vault = await ListFixture.GetAsync(admin, $"/api/admin/batches/{batch.BatchCode}/contracts?pageSize=100");
        Assert.Equal(numbers.Select(n => Row(n.Key, null, AwaitsMoney(n.Value))).Order(), Rows(vault.GetProperty("items").EnumerateArray()));

        // Đang chờ Admin đối chiếu bản ký tay thì chưa chờ tiền: dấu này và nhóm của dòng luôn khớp nhau.
        bool AwaitsMoney(State s) => !legacy && !s.Scan && s is { Status: "InvestorSigned", Money: Money.HeldUnpaid };
    }

    [Fact]
    public async Task What_the_reader_has_to_do_comes_first_also_when_newer_contracts_wait_for_the_other_side()
    {
        var farmer = await f.CreateFarmerAsync(1);
        var investorId = await f.CreateUserAsync("Nhà đầu tư", Roles.Investor);
        var batch = await NewBatchAsync(farmer.OperatorId);
        async Task<string> Add(string status, Money money, bool scan = false)
            => (await ContractAsync(batch.BatchId, investorId, new State(status, money, scan, null, null))).ContractNo;
        var ready = await Add("InvestorSigned", Money.HeldPaid);
        var toPay = await Add("InvestorSigned", Money.HeldUnpaid);
        var toSign = await Add("Draft", Money.HeldUnpaid);
        var done = await Add("FullySigned", Money.Confirmed);
        var scan = await Add("InvestorSigned", Money.HeldPaid, scan: true);
        var gone = await Add("Void", Money.LapsedUnpaid);
        using var farm = farmer.Client(f);
        using var investor = f.Client(investorId, Roles.Investor);

        Assert.Equal([ready, scan, toSign, toPay, done, gone], ListFixture.Values(await ListFixture.GetAsync(farm, "/api/operator/contracts/paged"), "contractNo"));
        // Chờ ký đứng trước chờ chuyển khoản: trang hợp đồng tự mở hợp đồng chờ ký ở trang 1.
        Assert.Equal([toSign, toPay, scan, ready, done, gone], ListFixture.Values(await ListFixture.GetAsync(investor, "/api/me/contracts/paged"), "contractNo"));
        // Ứng dụng mobile đọc bản không phân trang, cùng thứ tự.
        Assert.Equal([ready, scan, toSign, toPay, done, gone],
            (await ListFixture.GetAsync(farm, "/api/operator/contracts")).EnumerateArray().Select(c => c.GetProperty("contractNo").GetString()!));
    }
}
