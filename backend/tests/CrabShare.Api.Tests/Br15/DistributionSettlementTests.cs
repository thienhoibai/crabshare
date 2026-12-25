using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

public sealed partial class DeliveryTests
{
    /// <summary>
    /// Quyết toán trọn vòng: Lô lỗ gần hết vốn, một nhà đầu tư còn nợ tiền cua đã mua, con cua cuối chia cho một người và người đó phải trả thêm.
    /// Bù chia cua, trừ nợ và tiền trả thêm cùng vào một bảng mà số dư tài khoản Lô vẫn khớp tổng cần chi tới từng đồng.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Split_crabs_a_top_up_and_an_investor_debt_settle_together_with_a_matching_balance(bool disputed)
    {
        var (s, _, _, _) = await OverdueDebtAsync(50);
        await using (var db = f.OpenDb())
        {
            await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, "Selling"));
            await db.Offers.Where(o => o.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(o => o.PricePerKg, 3_000_000m));
        }
        await GradeAsync(s, (await ReceiveAsync(s.Batch, 1))[0], LSpecial);
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            db.CollectiveDecisions.Add(new CollectiveDecision
            {
                DecisionNo = $"QD{Guid.NewGuid():N}"[..12], BatchId = s.Batch.BatchId, DecisionKind = "SurplusSale", Proposal = "Cua còn lại", ProposedBy = s.Batch.Farmer.UserId,
                OpenedAt = now.AddDays(-2), ClosesAt = now.AddMinutes(-1), DecidedAt = now, Status = "Rejected", EligibleCapital = 2, YesCapital = 0, NoCapital = 2,
            });
            await db.SaveChangesAsync();
            await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, "Selling").SetProperty(b => b.SellingStartedAt, now.AddDays(-14).AddMinutes(-1)));
        }
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DirectSaleService>().SplitDueDistributionsAsync(default));

        var order = Assert.Single((await s.Farmer.GetFromJsonAsync<JsonElement>($"/api/batches/{s.Batch.Code}/distributions")).EnumerateArray().ToList());
        var no = order.GetProperty("orderNo").GetString()!;
        var receiver = order.GetProperty("investorId").GetInt64();
        var over = order.GetProperty("value").GetInt64() - order.GetProperty("targetValue").GetInt64();
        using var investor = f.Client(receiver, Roles.Investor);
        var topUp = (await investor.GetFromJsonAsync<JsonElement>("/api/me/distributions")).EnumerateArray().Single(o => o.GetProperty("orderNo").GetString() == no).GetProperty("topUp");
        var due = topUp.GetProperty("amount").GetInt64();
        Assert.InRange(due, 1, over - 1); // tiền chia ước tính bù được một phần, phần còn lại trả thêm
        await Br15Scenario.PayAsync(f, topUp.GetProperty("referenceCode").GetString()!);
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/distributions/{no}/propose", new { handoverAt = DateTimeOffset.UtcNow.AddHours(2) }));
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("chia"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        await Br15Fixture.Body(await s.Farmer.PostAsync($"/api/distributions/{no}/hand-over", new MultipartFormDataContent { { photo, "Photo", "photo.jpg" } }));
        using var admin = f.Admin();
        long compensation = 0;
        if (disputed)
        {
            // Nhà đầu tư báo chưa nhận, Admin xác nhận: trại đền bằng tiền đúng giá trị phần cua, quyết toán cộng cho người đó.
            await Br15Fixture.Body(await Br15Fixture.PostJson(investor, $"/api/distributions/{no}/not-received", new { note = "Không nhận được cua" }));
            var upheld = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/distributions/{no}/uphold-not-received", new { }));
            var owed = upheld.GetProperty("compensation");
            compensation = owed.GetProperty("amount").GetInt64();
            Assert.Equal(order.GetProperty("value").GetInt64(), compensation);
            Assert.Equal("Delivered", upheld.GetProperty("status").GetString());
            Assert.Equal("distribution.upheld", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, $"/api/admin/distributions/{no}/confirm-received", new { })));
            var url = $"/api/payment-requests/{owed.GetProperty("paymentRequestId").GetInt64()}";
            Assert.Equal(HttpStatusCode.OK, (await s.Farmer.GetAsync(url)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await investor.GetAsync(url)).StatusCode);
            var first = owed.GetProperty("referenceCode").GetString()!;
            await using (var db = f.OpenDb())
                await db.PaymentRequests.Where(r => r.ReferenceCode == first).ExecuteUpdateAsync(u => u.SetProperty(r => r.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
            var renewed = (await Br15Fixture.Body(await s.Farmer.PostAsync($"/api/distributions/{no}/compensation", null))).GetProperty("compensation");
            Assert.NotEqual(first, renewed.GetProperty("referenceCode").GetString());
            await Br15Scenario.PayAsync(f, renewed.GetProperty("referenceCode").GetString()!);
            Assert.Equal("Completed", (await investor.GetFromJsonAsync<JsonElement>("/api/me/distributions")).EnumerateArray()
                .Single(o => o.GetProperty("orderNo").GetString() == no).GetProperty("status").GetString());
        }
        else await Br15Fixture.Body(await Br15Fixture.PostJson(investor, $"/api/distributions/{no}/received", new { }));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<SettlementReadinessService>().AdvanceAsync(CancellationToken.None);

        var draft = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/batches/{s.Batch.Code}/settlements", new { }));
        var id = draft.GetProperty("settlementId").GetInt64();
        var lines = draft.GetProperty("lines").EnumerateArray().ToList();
        Assert.All(lines, l => Assert.True(l.GetProperty("netPayout").GetInt64() >= 0));
        Assert.True(lines.Single(l => l.GetProperty("investorId").GetInt64() == s.Customer.UserId).GetProperty("debtOffset").GetInt64() > 0);
        // Tổng tiền chia sau bù = vốn + phần lãi lỗ + tiền trả thêm − nợ đã trừ: cua chia không làm sinh ra hay mất đi đồng nào.
        long Sum(string name) => lines.Sum(l => l.GetProperty(name).GetInt64());
        Assert.Equal(Sum("capitalReturn") + Sum("profitShare") + due + compensation - Sum("debtOffset"), Sum("netPayout"));

        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/settlements/{id}/propose", new { feedbackDays = 7 }));
        await Br15Fixture.Body(await admin.PostAsync($"/api/dev/settlements/{id}/end-feedback-window", null));
        // Duyệt được nghĩa là số dư tài khoản Lô khớp tổng cần chi tới từng đồng.
        Assert.Equal("Approved", (await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null))).GetProperty("status").GetString());
    }
}
