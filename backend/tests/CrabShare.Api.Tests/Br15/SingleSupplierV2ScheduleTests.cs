using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// Kiểm thử Q02, Q04, Q05 cho phân công lịch kiểm đầu vào trước GR và xử lý sự cố lịch hẹn (WF-04 V2).
/// </summary>
[Trait("Category", "Database")]
public sealed class SingleSupplierV2ScheduleTests : IClassFixture<SingleSupplierV2Fixture>
{
    private readonly SingleSupplierV2Fixture f;

    public SingleSupplierV2ScheduleTests(SingleSupplierV2Fixture f)
    {
        this.f = f;
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero));
    }
    private DateOnly TodayVn() => DateOnly.FromDateTime(f.Clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);

    internal static async Task<long> CreateSupplierAsync(SingleSupplierV2Fixture f, string name)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var party = new Party
        {
            LegalName = name,
            PartyType = "Household",
            VerificationStatus = "Verified",
            VerifiedAt = now,
            RegisteredAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        party.Roles.Add(new PartnerRole
        {
            RoleType = "Supplier",
            Status = "Active",
            ValidFrom = now,
            CreatedAt = now,
            UpdatedAt = now,
        });
        db.Parties.Add(party);
        await db.SaveChangesAsync();
        return party.PartyId;
    }

    internal static MultipartFormDataContent MakePdfForm()
    {
        var pdfBytes = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj <<>> endobj\ntrailer <<>>\n%%EOF\n");
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdfBytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse("application/pdf");
        form.Add(file, "file", "agreement.pdf");
        form.Add(new StringContent("Thoả thuận vựa"), "note");
        return form;
    }

    internal static async Task<(Br15Fixture.Farmer Farmer, string Code, long BatchId, long SupplierId, int TermsVersion)> OpenV2BatchNoQcAsync(
        SingleSupplierV2Fixture f, int planned = 40, long? supplierId = null)
    {
        var farmer = await f.CreateFarmerAsync(slots: planned + 10);
        var supId = supplierId ?? await CreateSupplierAsync(f, $"Vựa Sched {f.Next()}");

        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", new
        {
            title = $"Lô Sched {Guid.NewGuid():N}"[..18],
            crabType = "FatteningMudCrab",
            plannedQuantity = planned,
            hasHolding = true,
            holdingDays = 30,
            deliveryRadiusKm = 100,
            survivalThresholdPct = 85m,
            baseRemunerationPct = 20m,
            settlementBasis = "StandardCost",
            supplierPartyId = supId,
            inputWeightBracketId = "350-450",
            supplierAgreementNote = "Cam kết vựa giao chuẩn cỡ",
            offers = new[] { new { specCode = "FAT-XXL-G1", pricePerKg = 440_000L } },
        }));
        var code = created.GetProperty("batchCode").GetString()!;

        var seedKg = decimal.Round(planned * 400m / 1000m, 3);
        var withCost = await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", new
        {
            inputWeightBracketId = "350-450", seedWeightTolerancePct = 5m,
            items = new object[]
            {
                new { category = "Seed", description = "Cua đầu vào", quantity = seedKg, unit = "kg", unitPrice = 250_000L },
                new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Theo định mức" },
                new { category = "Utilities", description = "Điện nước", quantity = 1m, unit = "vụ", unitPrice = 500_000L, basis = "Theo định mức" },
            },
        }, Br15Fixture.Json));
        var perCrab = withCost.GetProperty("costPlan").GetProperty("costPerCrab").GetInt64();

        using var proofRes = await client.PostAsync($"/api/batches/{code}/supplier-agreement-proof", MakePdfForm());
        var withProof = await Br15Fixture.Body(proofRes);
        var tv = withProof.GetProperty("supplierTerms").GetProperty("termsVersion").GetInt32();

        await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/submit", new
        {
            termsVersion = tv,
            supplierTermsConfirmed = true,
        }));

        using var admin = f.Admin();
        var now = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = now,
            fundingDeadline = now.AddDays(5),
        }));

        long batchId;
        await using (var db = f.OpenDb())
        {
            var b = await db.Batches.SingleAsync(x => x.BatchCode == code);
            b.MinPreorderRatioPct = 0m;
            await db.SaveChangesAsync();
            batchId = b.BatchId;
        }

        await Br15Scenario.ConfirmedContributionAsync(f, batchId, planned * perCrab);
        await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{code}/open-early", null));
        return (farmer, code, batchId, supId, tv);
    }

    [Fact]
    public async Task Q02_concurrent_confirm_same_key_assigns_single_pre_gr_qc_schedule_without_gr_or_payable()
    {
        var qc1 = await f.CreateUserAsync("QC Q02-1", Roles.QcInspector);
        var qc2 = await f.CreateUserAsync("QC Q02-2", Roles.QcInspector);
        var (farmer, code, batchId, _, tv) = await OpenV2BatchNoQcAsync(f);

        using var client = farmer.Client(f);
        var preview = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/sourcing-preview"));
        Assert.False(preview.TryGetProperty("qcUserId", out _));
        Assert.True(preview.GetProperty("availableSlots").GetArrayLength() >= 1);

        var sameKey = $"q02-idem-{Guid.NewGuid():N}";
        HttpRequestMessage MakeReq() => new(HttpMethod.Post, $"/api/batches/{code}/procurement-orders/confirm")
        {
            Content = JsonContent.Create(new { termsVersion = tv, scheduledSlotCode = "S08_10", idempotencyKey = sameKey }, options: Br15Fixture.Json),
            Headers = { { "Idempotency-Key", sameKey } },
        };

        using var rA = MakeReq();
        using var rB = MakeReq();
        var res = await Task.WhenAll(client.SendAsync(rA), client.SendAsync(rB));
        Assert.All(res, r => Assert.True(r.IsSuccessStatusCode, $"Status {r.StatusCode}"));

        var bodyA = await Br15Fixture.Body(res[0]);
        var bodyB = await Br15Fixture.Body(res[1]);
        var poNo = bodyA.GetProperty("poNo").GetString()!;
        Assert.Equal(poNo, bodyB.GetProperty("poNo").GetString());
        Assert.Equal("PendingQcResponse", bodyA.GetProperty("scheduleStatus").GetString());

        await using var db = f.OpenDb();
        var pos = await db.ProcurementOrders.Where(p => p.BatchId == batchId).ToListAsync();
        var poId = Assert.Single(pos).SupplyRecordId;
        var assignments = await db.QcAssignments.Where(a => a.TargetType == "ProcurementOrder" && a.TargetId == poId && a.Status == "Assigned").ToListAsync();
        var activeAssign = Assert.Single(assignments);
        Assert.Equal(0, await db.GoodsReceipts.CountAsync(g => g.BatchId == batchId));
        Assert.Equal(0, await db.SupplierPayables.CountAsync(p => p.BatchId == batchId));

        // QC được phân thấy ngay nhiệm vụ PO schedule TRƯỚC ngày giao; QC còn lại không thấy
        var otherQcId = activeAssign.QcUserId == qc1 ? qc2 : qc1;
        using var assignedClient = f.Client(activeAssign.QcUserId, Roles.QcInspector);
        using var otherClient = f.Client(otherQcId, Roles.QcInspector);

        var myTasks = await Br15Fixture.Body(await assignedClient.GetAsync("/api/qc/tasks"));
        var poTask = Assert.Single(myTasks.EnumerateArray(), t => t.GetProperty("batchCode").GetString() == code);
        Assert.Equal("ProcurementOrder", poTask.GetProperty("targetType").GetString());
        Assert.Equal(poNo, poTask.GetProperty("poNo").GetString());
        Assert.Equal("S08_10", poTask.GetProperty("scheduledSlotCode").GetString());
        Assert.Equal("Pending", poTask.GetProperty("responseStatus").GetString());

        var otherTasks = await Br15Fixture.Body(await otherClient.GetAsync("/api/qc/tasks"));
        Assert.DoesNotContain(otherTasks.EnumerateArray(), t => t.GetProperty("batchCode").GetString() == code);

        // Trước khi QC nhận lịch -> chặn tạo GR OnSite
        var grBeforeAccept = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 40,
        });
        Assert.Equal("sourcing.qc_schedule_not_confirmed", await Br15Fixture.ErrorCode(grBeforeAccept));
    }

    [Fact]
    public async Task Q04_qc_decline_reschedule_and_old_qc_actions_blocked_while_gr_keeps_new_qc()
    {
        var qc1 = await f.CreateUserAsync("QC Q04-1", Roles.QcInspector);
        var qc2 = await f.CreateUserAsync("QC Q04-2", Roles.QcInspector);
        var (farmer, code, batchId, _, tv) = await OpenV2BatchNoQcAsync(f);

        using var client = farmer.Client(f);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders/confirm", new
        {
            termsVersion = tv,
            scheduledSlotCode = "S10_12",
            idempotencyKey = $"q04-{Guid.NewGuid():N}",
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        await using var db1 = f.OpenDb();
        var poId = await db1.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.SupplyRecordId).SingleAsync();
        var a1 = await db1.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == poId && a.Status == "Assigned");
        var firstQcId = a1.QcUserId;
        var secondQcId = firstQcId == qc1 ? qc2 : qc1;

        // QC1 từ chối lịch với lý do -> lưu lý do, tự đổi sang QC khác, QC1 mất quyền thao tác
        using var qc1Client = f.Client(firstQcId, Roles.QcInspector);
        var declineRes = await Br15Fixture.Body(await Br15Fixture.PostJson(qc1Client, $"/api/qc/assignments/{a1.QcRecordId}/respond", new
        {
            decision = "Decline",
            scheduleVersion = a1.ScheduleVersion,
            reason = "Bận lịch kiểm tra tại huyện khác",
        }));
        Assert.False(string.IsNullOrWhiteSpace(declineRes.GetProperty("scheduleStatus").GetString()));

        await using (var dbCheck = f.OpenDb())
        {
            var declinedRow = await dbCheck.QcAssignments.AsNoTracking().SingleAsync(a => a.QcRecordId == a1.QcRecordId);
            Assert.Equal("Declined", declinedRow.ResponseStatus);
            Assert.Equal("Bận lịch kiểm tra tại huyện khác", declinedRow.ChangeReason);

            var active = await dbCheck.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == poId && a.Status == "Assigned");
            Assert.NotEqual(firstQcId, active.QcUserId);
            secondQcId = active.QcUserId;
        }

        // QC1 thử phản hồi lại lần nữa trên assignment cũ -> bị từ chối
        var retryOldQc = await Br15Fixture.PostJson(qc1Client, $"/api/qc/assignments/{a1.QcRecordId}/respond", new
        {
            decision = "Accept",
            scheduleVersion = a1.ScheduleVersion,
        });
        Assert.Equal("qc.schedule_already_responded", await Br15Fixture.ErrorCode(retryOldQc));

        // Trại đổi sang khung giờ S14_16 trong ngày giao dự kiến -> phiên bản tăng và gán QC mới, QC mới nhận lịch
        var rescheduleDate = po.GetProperty("scheduledDate").GetString()!;
        var currentVer = declineRes.GetProperty("scheduleVersion").GetInt32();
        var rescheduled = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = rescheduleDate,
            scheduledSlotCode = "S14_16",
            expectedScheduleVersion = currentVer,
            reason = "Đổi sang buổi chiều theo xe hàng",
        }));
        var ver2 = rescheduled.GetProperty("scheduleVersion").GetInt32();
        Assert.True(ver2 > a1.ScheduleVersion);

        await using (var db2 = f.OpenDb())
        {
            var poNow = await db2.ProcurementOrders.AsNoTracking().SingleAsync(p => p.SupplyRecordId == poId);
            var a2 = await db2.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == poId && a.Status == "Assigned");
            secondQcId = a2.QcUserId;
            using var qc2Client = f.Client(secondQcId, Roles.QcInspector);
            var accepted = await Br15Fixture.Body(await Br15Fixture.PostJson(qc2Client, $"/api/qc/assignments/{a2.QcRecordId}/respond", new
            {
                decision = "Accept",
                scheduleVersion = ver2,
            }));
            Assert.Equal("Confirmed", accepted.GetProperty("scheduleStatus").GetString());
            await CheckInWithinWindowAsync(qc2Client, a2.QcRecordId, poNow.ScheduledDate, poNow.ScheduledSlotCode);
        }

        // Lập GR -> dùng ĐÚNG QC mới (không bốc thăm lại), QC cũ thử kiểm cua bị 403 Forbidden
        var gr = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
        {
            originRegion = "Năm Căn, Cà Mau",
            harvestedOn = TodayVn(),
            declaredCount = 40,
        }));
        Assert.Equal(secondQcId, gr.GetProperty("qcUserId").GetInt64());
        var receiptNo = gr.GetProperty("receiptNo").GetString()!;

        if (firstQcId != secondQcId)
        {
            var unauthInspect = await Br15Fixture.PostJson(qc1Client, $"/api/goods-receipts/{receiptNo}/inspections", new
            {
                species = "Scylla paramamosain",
                sex = "Male",
                maturity = "Mature",
                speciesOk = true,
                alive = true,
                healthy = true,
                twoClaws = true,
                foodSafe = true,
                weightG = 400m,
                externalScaleReason = "Thử gửi từ QC cũ",
            });
            Assert.Equal(HttpStatusCode.Forbidden, unauthInspect.StatusCode);
        }
    }

    [Fact]
    public async Task Q05_qc_noshow_incident_blocks_first_delivery_remote_even_at_zero_pct_and_admin_reassigns()
    {
        await f.CreateUserAsync("QC Q05-1", Roles.QcInspector);
        var replacementQcId = await f.CreateUserAsync("QC Q05-2", Roles.QcInspector);
        var (farmer, code, batchId, _, tv) = await OpenV2BatchNoQcAsync(f);

        using var client = farmer.Client(f);
        using var admin = f.Admin();
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders/confirm", new
        {
            termsVersion = tv,
            scheduledSlotCode = "S08_10",
            idempotencyKey = $"q05-{Guid.NewGuid():N}",
        }));
        var poNo = po.GetProperty("poNo").GetString()!;

        long oldQcId;
        await using (var db = f.OpenDb())
        {
            var poId = await db.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.SupplyRecordId).SingleAsync();
            var a = await db.QcAssignments.AsNoTracking().SingleAsync(x => x.TargetType == "ProcurementOrder" && x.TargetId == poId && x.Status == "Assigned");
            oldQcId = a.QcUserId;
            using var qcOld = f.Client(oldQcId, Roles.QcInspector);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcOld, $"/api/qc/assignments/{a.QcRecordId}/respond", new
            {
                decision = "Accept",
                scheduleVersion = a.ScheduleVersion,
            }));
        }

        // Báo sự cố QC không tới -> ScheduleStatus = IncidentReported, ghi cảnh báo Admin, không tạo GR/nợ/bù
        var incident = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule-incident", new
        {
            incidentKind = "QcNoShow",
            reason = "Quá giờ hẹn 45 phút chưa thấy QC tới trại",
        }));
        Assert.Equal("IncidentReported", incident.GetProperty("scheduleStatus").GetString());

        await using (var dbCheck = f.OpenDb())
        {
            Assert.Equal(0, await dbCheck.GoodsReceipts.CountAsync(g => g.BatchId == batchId));
            Assert.Equal(0, await dbCheck.SupplierPayables.CountAsync(p => p.BatchId == batchId));
            Assert.Null(await dbCheck.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.ShortageStartedAt).SingleAsync());
            Assert.True(await dbCheck.Alerts.AnyAsync(a => a.BatchId == batchId));
        }

        // Kể cả khi RemoteIntakeMinOnSitePct = 0, lần giao đầu V2 vẫn KHÔNG cho gửi Remote
        var eff = f.Clock.GetUtcNow();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/parameters", new
        {
            key = "RemoteIntakeMinOnSitePct",
            value = 0m,
            effectiveFrom = eff,
            note = "Test Q05 ngưỡng 0%",
        }));
        try
        {
            var remoteFirst = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Năm Căn, Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 5,
                inspectionMode = "Remote",
            });
            Assert.Equal("sourcing.first_receipt_must_be_onsite", await Br15Fixture.ErrorCode(remoteFirst));
        }
        finally
        {
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/parameters", new
            {
                key = "RemoteIntakeMinOnSitePct",
                value = 80m,
                effectiveFrom = eff.AddSeconds(1),
                note = "Khôi phục ngưỡng 80%",
            }));
        }

        // Admin bố trí lại QC cho PO -> phân ngẫu nhiên QC mới khác QC báo vắng (BR-017)
        var reassigned = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/reassign-qc", new
        {
            reason = "Bố trí QC dự phòng sau khi QC cũ vắng mặt",
        }));
        Assert.Equal("PendingQcResponse", reassigned.GetProperty("scheduleStatus").GetString());
        var newQcId = reassigned.GetProperty("scheduledQcUserId").GetInt64();
        Assert.True(newQcId > 0);
        Assert.NotEqual(oldQcId, newQcId);
    }

    private async Task<long> CreatePhotoAsync(long batchId, string slotCode, long operatorId, string kind = "ScaleTicket")
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        var ev = new Evidence
        {
            BatchId = batchId,
            SlotId = null,
            MediaType = "Photo",
            FileUri = $"test/{Guid.NewGuid():N}.jpg",
            Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
            CapturedAt = now,
            ReceivedAt = now,
            Source = "InAppCapture",
            EvidenceKind = kind,
            ReviewStatus = "Accepted",
            CreatedAt = now,
        };
        db.Evidences.Add(ev);
        await db.SaveChangesAsync();
        return ev.EvidenceRecordId;
    }

    private async Task CheckInWithinWindowAsync(HttpClient qc, long assignmentId, DateOnly? schedDate, string? slotCode)
    {
        var now = f.Clock.GetUtcNow();
        if (schedDate is { } sDate && !string.IsNullOrWhiteSpace(slotCode)
            && CrabShare.Api.Features.Quality.QcScheduleSlots.StartTimeVn(sDate, slotCode) is { } slotStart
            && now < slotStart.AddMinutes(-30))
        {
            f.Clock.SetUtcNow(slotStart.AddMinutes(-10));
        }
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{assignmentId}/check-in", new { }));
    }

    private async Task<long> ConfirmAcceptAndCheckInAsync(
        HttpClient farmerClient, string batchCode, string slotCode = "S10_12", string? scheduledDate = null)
    {
        var preview = await Br15Fixture.Body(await farmerClient.GetAsync($"/api/batches/{batchCode}/sourcing-preview"));
        JsonElement po;
        if (!string.IsNullOrEmpty(scheduledDate))
        {
            var poNoPre = preview.GetProperty("existingPoNo").GetString()!;
            var ver = preview.GetProperty("scheduleVersion").GetInt32();
            po = await Br15Fixture.Body(await Br15Fixture.PostJson(farmerClient, $"/api/procurement-orders/{poNoPre}/schedule", new
            {
                scheduledDate,
                scheduledSlotCode = slotCode,
                expectedScheduleVersion = ver,
                idempotencyKey = $"conf-{Guid.NewGuid():N}",
            }));
        }
        else
        {
            var tv = preview.GetProperty("termsVersion").GetInt32();
            po = await Br15Fixture.Body(await Br15Fixture.PostJson(farmerClient, $"/api/batches/{batchCode}/procurement-orders/confirm", new
            {
                termsVersion = tv,
                scheduledSlotCode = slotCode,
                idempotencyKey = $"conf-{Guid.NewGuid():N}",
            }));
        }
        var poNo = po.GetProperty("poNo").GetString()!;
        ProcurementOrder poRow;
        QcAssignment? a;
        await using (var db = f.OpenDb())
        {
            poRow = await db.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poNo);
            a = await db.QcAssignments.AsNoTracking().SingleOrDefaultAsync(x => x.TargetType == "ProcurementOrder" && x.TargetId == poRow.SupplyRecordId && x.Status == "Assigned");
        }
        if (a is null)
        {
            using var admin = f.Admin();
            await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/reassign-qc", new
            {
                reason = "Admin bố trí QC cho khung giờ gần",
            }));
            await using var db2 = f.OpenDb();
            poRow = await db2.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poNo);
            a = await db2.QcAssignments.AsNoTracking().SingleAsync(x => x.TargetType == "ProcurementOrder" && x.TargetId == poRow.SupplyRecordId && x.Status == "Assigned");
        }
        using var qc = f.Client(a.QcUserId, Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{a.QcRecordId}/respond", new
        {
            decision = "Accept",
            scheduleVersion = a.ScheduleVersion ?? poRow.ScheduleVersion,
        }));
        await CheckInWithinWindowAsync(qc, a.QcRecordId, poRow.ScheduledDate, poRow.ScheduledSlotCode);
        return a.QcUserId;
    }

    private async Task InspectAsync(HttpClient qcClient, string receiptNo, long batchId, long operatorId, decimal weightG)
    {
        var evId = await CreatePhotoAsync(batchId, "INTAKE", operatorId, "ScaleTicket");
        await Br15Fixture.Body(await Br15Fixture.PostJson(qcClient, $"/api/goods-receipts/{receiptNo}/inspections", new
        {
            species = "Scylla paramamosain",
            sex = "Male",
            maturity = "Mature",
            speciesOk = true,
            alive = true,
            healthy = true,
            twoClaws = true,
            foodSafe = true,
            weightG,
            externalScaleReason = "Cân bàn tại trại",
            intakeEvidenceId = evId,
        }));
    }

    [Fact]
    public async Task R01_replacement_deadline_blocks_slots_ending_or_straddling_due_and_admin_late_approval_preserves_original_due()
    {
        await f.CreateUserAsync("QC R01-1", Roles.QcInspector);
        await f.CreateUserAsync("QC R01-2", Roles.QcInspector);
        var savedClock = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero)); // 08:00 VN
            var (farmer, code, batchId, _, _) = await OpenV2BatchNoQcAsync(f);
            using var client = farmer.Client(f);
            using var admin = f.Admin();
            var qcId = await ConfirmAcceptAndCheckInAsync(client, code, "S10_12", "2026-12-14");
            var orders = await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/procurement-orders"));
            var poNo = orders[0].GetProperty("poNo").GetString()!;

            var gr = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 40,
            }));
            var rNo = gr.GetProperty("receiptNo").GetString()!;
            using var qcClient = f.Client(qcId, Roles.QcInspector);
            for (var i = 0; i < 36; i++)
                await InspectAsync(qcClient, rNo, batchId, farmer.OperatorId, 400m);
            for (var i = 0; i < 4; i++)
                await InspectAsync(qcClient, rNo, batchId, farmer.OperatorId, 300m);

            // Đóng phiếu lúc 15:00 VN -> hạn giao bù gốc = 15/12 15:00 VN
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 8, 0, 0, TimeSpan.Zero));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcClient, $"/api/goods-receipts/{rNo}/complete", new { discrepancyReason = "Thiếu 4" }));

            var slotsDay1 = await Br15Fixture.Body(await client.GetAsync($"/api/procurement-orders/{poNo}/schedule-slots?date=2026-12-15"));
            var slotMap = slotsDay1.GetProperty("slots").EnumerateArray().ToDictionary(s => s.GetProperty("slotCode").GetString()!, s => s);
            Assert.True(slotMap["S08_10"].GetProperty("available").GetBoolean());
            Assert.True(slotMap["S10_12"].GetProperty("available").GetBoolean());
            Assert.False(slotMap["S14_16"].GetProperty("available").GetBoolean()); // Vắt ngang 15:00
            Assert.False(slotMap["S16_18"].GetProperty("available").GetBoolean()); // Sau 15:00
            Assert.False(string.IsNullOrWhiteSpace(slotMap["S14_16"].GetProperty("unavailableReason").GetString()));

            var ver = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/procurement-orders")))[0].GetProperty("scheduleVersion").GetInt32();
            var straddleErr = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = "2026-12-15",
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = ver,
            });
            Assert.Equal("sourcing.replacement_overdue", await Br15Fixture.ErrorCode(straddleErr));
            var afterErr = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = "2026-12-15",
                scheduledSlotCode = "S16_18",
                expectedScheduleVersion = ver,
            });
            Assert.Equal("sourcing.replacement_overdue", await Br15Fixture.ErrorCode(afterErr));

            // Quá hạn gốc 15/12 15:05 VN -> timeout -> Admin duyệt giao trễ tới 16/12 11:00 VN
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 15, 8, 5, 0, TimeSpan.Zero));
            await using (var scope = f.Factory.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<Features.Sourcing.GoodsReceiptTimeoutService>().RunAsync();

            var originalDue = new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero);
            var lateDue = new DateTimeOffset(2026, 12, 16, 4, 0, 0, TimeSpan.Zero); // 11:00 VN
            var approved = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/procurement-orders/{poNo}/shortage-resolution", new
            {
                decision = "ApproveLateDelivery",
                reason = "Chấp thuận giao muộn tới 11h ngày 16/12",
                lateDeliveryDueAt = lateDue,
            }));
            Assert.Equal(originalDue, approved.GetProperty("replacementDueAt").GetDateTimeOffset());
            Assert.Equal(lateDue, approved.GetProperty("lateDeliveryDueAt").GetDateTimeOffset());

            var lateTooLong = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = "2026-12-16",
                scheduledSlotCode = "S10_12",
                expectedScheduleVersion = approved.GetProperty("scheduleVersion").GetInt32(),
            });
            Assert.Equal("sourcing.replacement_overdue", await Br15Fixture.ErrorCode(lateTooLong));

            var lateOk = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = "2026-12-16",
                scheduledSlotCode = "S08_10",
                expectedScheduleVersion = approved.GetProperty("scheduleVersion").GetInt32(),
            }));
            Assert.Equal("S08_10", lateOk.GetProperty("scheduledSlotCode").GetString());
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }

    [Fact]
    public async Task R03_onsite_gr_blocked_before_and_after_slot_window_unless_qc_checked_in()
    {
        await f.CreateUserAsync("QC R03", Roles.QcInspector);
        var savedClock = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero));
            var (farmer, code, _, _, tv) = await OpenV2BatchNoQcAsync(f);
            using var client = farmer.Client(f);
            var po = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders/confirm", new
            {
                termsVersion = tv,
                scheduledSlotCode = "S10_12",
                idempotencyKey = $"r03-{Guid.NewGuid():N}",
            }));
            var poNo = po.GetProperty("poNo").GetString()!;
            var schedDate = DateOnly.Parse(po.GetProperty("scheduledDate").GetString()!);

            long assignId, qcId;
            await using (var db = f.OpenDb())
            {
                var poId = await db.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.SupplyRecordId).SingleAsync();
                var a = await db.QcAssignments.AsNoTracking().SingleAsync(x => x.TargetType == "ProcurementOrder" && x.TargetId == poId && x.Status == "Assigned");
                assignId = a.QcRecordId;
                qcId = a.QcUserId;
            }
            using var qcClient = f.Client(qcId, Roles.QcInspector);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcClient, $"/api/qc/assignments/{assignId}/respond", new
            {
                decision = "Accept",
                scheduleVersion = po.GetProperty("scheduleVersion").GetInt32(),
            }));

            // Trước khung giờ 10:00–12:00 VN của scheduledDate -> chặn tạo GR nếu QC chưa check-in
            var slotDay = new DateTimeOffset(schedDate.ToDateTime(new TimeOnly(9, 30)), TimeSpan.FromHours(7));
            f.Clock.SetUtcNow(slotDay.ToUniversalTime());
            var earlyGr = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = schedDate,
                declaredCount = 40,
            });
            Assert.Equal("sourcing.receipt_before_schedule", await Br15Fixture.ErrorCode(earlyGr));

            // Sau khung giờ 12:00 VN -> chặn tạo GR nếu QC chưa check-in
            f.Clock.SetUtcNow(new DateTimeOffset(schedDate.ToDateTime(new TimeOnly(12, 5)), TimeSpan.FromHours(7)).ToUniversalTime());
            var lateGr = await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = schedDate,
                declaredCount = 40,
            });
            Assert.Equal("sourcing.schedule_window_passed", await Br15Fixture.ErrorCode(lateGr));

            // Quay lại trước khi ca kết thúc, QC xác nhận có mặt tại trại -> tạo GR sớm thành công
            f.Clock.SetUtcNow(slotDay.ToUniversalTime());
            var checkInRes = await Br15Fixture.Body(await Br15Fixture.PostJson(qcClient, $"/api/qc/assignments/{assignId}/check-in", new { }));
            Assert.Equal(poNo, checkInRes.GetProperty("poNo").GetString());

            var okGr = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = schedDate,
                declaredCount = 40,
            }));
            Assert.Equal("Inspecting", okGr.GetProperty("status").GetString());
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }

    [Fact]
    public async Task R04_remote_full_replacement_cancels_excess_onsite_schedule_partial_keeps_it_and_po_received_releases_leftover()
    {
        await f.CreateUserAsync("QC R04", Roles.QcInspector);
        var savedClock = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero));
            var (farmer, code, batchId, _, _) = await OpenV2BatchNoQcAsync(f);
            using var client = farmer.Client(f);
            using var admin = f.Admin();
            var qcId = await ConfirmAcceptAndCheckInAsync(client, code, "S10_12", "2026-12-14");
            var poNo = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;

            var gr1 = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 40,
            }));
            var r1No = gr1.GetProperty("receiptNo").GetString()!;
            using var qcClient = f.Client(qcId, Roles.QcInspector);
            for (var i = 0; i < 36; i++)
                await InspectAsync(qcClient, r1No, batchId, farmer.OperatorId, 400m);
            for (var i = 0; i < 4; i++)
                await InspectAsync(qcClient, r1No, batchId, farmer.OperatorId, 300m);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcClient, $"/api/goods-receipts/{r1No}/complete", new { discrepancyReason = "Thiếu 4" }));

            // Đặt lịch kiểm trực tiếp cho đợt giao bù (4 con thiếu) -> QC nhận lịch
            var curVer = (await Br15Fixture.Body(await client.GetAsync($"/api/batches/{code}/procurement-orders")))[0].GetProperty("scheduleVersion").GetInt32();
            var repSched = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
            {
                scheduledDate = "2026-12-14",
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = curVer,
            }));
            await using (var db = f.OpenDb())
            {
                var poId = await db.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.SupplyRecordId).SingleAsync();
                var a = await db.QcAssignments.AsNoTracking().SingleAsync(x => x.TargetType == "ProcurementOrder" && x.TargetId == poId && x.Status == "Assigned");
                using var qcRep = f.Client(a.QcUserId, Roles.QcInspector);
                await Br15Fixture.Body(await Br15Fixture.PostJson(qcRep, $"/api/qc/assignments/{a.QcRecordId}/respond", new
                {
                    decision = "Accept",
                    scheduleVersion = repSched.GetProperty("scheduleVersion").GetInt32(),
                }));
            }

            // 1) Tạo phiếu Remote 1 phần (1 con, cancelExistingOnSiteSchedule = false) -> giữ nguyên lịch OnSite hiện có
            var rPart = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 1,
                inspectionMode = "Remote",
                cancelExistingOnSiteSchedule = false,
            }));
            var rPartNo = rPart.GetProperty("receiptNo").GetString()!;
            await using (var dbCheck1 = f.OpenDb())
            {
                var poRow = await dbCheck1.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poNo);
                Assert.Equal("Confirmed", poRow.ScheduleStatus);
                Assert.True(await dbCheck1.QcAssignments.AnyAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == poRow.SupplyRecordId && a.Status == "Assigned"));
            }

            var evPart = await CreatePhotoAsync(batchId, "INTAKE", farmer.OperatorId, "ScaleTicket");
            await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/goods-receipts/{rPartNo}/remote-intake", new
            {
                species = "Scylla paramamosain",
                sex = "Male",
                maturity = "Mature",
                speciesOk = true,
                alive = true,
                healthy = true,
                twoClaws = true,
                foodSafe = true,
                weightG = 400m,
                intakeEvidenceId = evPart,
            }));
            var submittedPart = await Br15Fixture.Body(await client.PostAsync($"/api/goods-receipts/{rPartNo}/submit-remote", null));
            using var qcPart = f.Client(submittedPart.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcPart, $"/api/goods-receipts/{rPartNo}/remote-review", new { decision = "Approve", note = "Đạt" }));

            // 2) Tạo phiếu Remote cho TOÀN BỘ 3 con thiếu còn lại với cancelExistingOnSiteSchedule = true -> giải phóng lịch OnSite thừa
            var rFull = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 3,
                inspectionMode = "Remote",
                cancelExistingOnSiteSchedule = true,
            }));
            await using (var dbCheck2 = f.OpenDb())
            {
                var poRow = await dbCheck2.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poNo);
                Assert.Equal("NotRequired", poRow.ScheduleStatus);
                Assert.False(await dbCheck2.QcAssignments.AnyAsync(a =>
                    (a.TargetType == "ProcurementOrder" || a.TargetType == "ProcurementOrderReschedule")
                    && a.TargetId == poRow.SupplyRecordId && a.Status == "Assigned"));
            }

            // 3) Thử kịch bản: Lô B đặt lịch giao bù OnSite nhưng nhận đủ qua Remote (cancelExistingOnSiteSchedule = false) -> khi PO chuyển Received, lịch thừa tự đóng
            var bExtra = await OpenV2BatchNoQcAsync(f);
            using var cExtra = bExtra.Farmer.Client(f);
            var qcExtraId = await ConfirmAcceptAndCheckInAsync(cExtra, bExtra.Code, "S10_12", "2026-12-14");
            var poExtraNo = (await Br15Fixture.Body(await cExtra.GetAsync($"/api/batches/{bExtra.Code}/procurement-orders")))[0].GetProperty("poNo").GetString()!;
            var grExtra1 = await Br15Fixture.Body(await Br15Fixture.PostJson(cExtra, $"/api/procurement-orders/{poExtraNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 40,
            }));
            var rExtra1No = grExtra1.GetProperty("receiptNo").GetString()!;
            using var qcExtraClient = f.Client(qcExtraId, Roles.QcInspector);
            for (var i = 0; i < 38; i++)
                await InspectAsync(qcExtraClient, rExtra1No, bExtra.BatchId, bExtra.Farmer.OperatorId, 400m);
            for (var i = 0; i < 2; i++)
                await InspectAsync(qcExtraClient, rExtra1No, bExtra.BatchId, bExtra.Farmer.OperatorId, 300m);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcExtraClient, $"/api/goods-receipts/{rExtra1No}/complete", new { discrepancyReason = "Thiếu 2" }));

            var extraVer = (await Br15Fixture.Body(await cExtra.GetAsync($"/api/batches/{bExtra.Code}/procurement-orders")))[0].GetProperty("scheduleVersion").GetInt32();
            await Br15Fixture.Body(await Br15Fixture.PostJson(cExtra, $"/api/procurement-orders/{poExtraNo}/schedule", new
            {
                scheduledDate = "2026-12-14",
                scheduledSlotCode = "S16_18",
                expectedScheduleVersion = extraVer,
            }));
            var rExtraRemote = await Br15Fixture.Body(await Br15Fixture.PostJson(cExtra, $"/api/procurement-orders/{poExtraNo}/receipts", new
            {
                originRegion = "Cà Mau",
                harvestedOn = TodayVn(),
                declaredCount = 2,
                inspectionMode = "Remote",
                cancelExistingOnSiteSchedule = false,
            }));
            var rExtraRemoteNo = rExtraRemote.GetProperty("receiptNo").GetString()!;
            for (var i = 0; i < 2; i++)
            {
                var ev = await CreatePhotoAsync(bExtra.BatchId, "INTAKE", bExtra.Farmer.OperatorId, "ScaleTicket");
                await Br15Fixture.Body(await Br15Fixture.PostJson(cExtra, $"/api/goods-receipts/{rExtraRemoteNo}/remote-intake", new
                {
                    species = "Scylla paramamosain",
                    sex = "Male",
                    maturity = "Mature",
                    speciesOk = true,
                    alive = true,
                    healthy = true,
                    twoClaws = true,
                    foodSafe = true,
                    weightG = 400m,
                    intakeEvidenceId = ev,
                }));
            }
            var submittedExtra = await Br15Fixture.Body(await cExtra.PostAsync($"/api/goods-receipts/{rExtraRemoteNo}/submit-remote", null));
            using var qcExtraRemote = f.Client(submittedExtra.GetProperty("qcUserId").GetInt64(), Roles.QcInspector);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcExtraRemote, $"/api/goods-receipts/{rExtraRemoteNo}/remote-review", new { decision = "Approve", note = "Đủ 40 con" }));

            await using var dbFinal = f.OpenDb();
            var finalPo = await dbFinal.ProcurementOrders.AsNoTracking().SingleAsync(p => p.PoNo == poExtraNo);
            Assert.Equal("Received", finalPo.Status);
            Assert.False(await dbFinal.QcAssignments.AnyAsync(a =>
                (a.TargetType == "ProcurementOrder" || a.TargetType == "ProcurementOrderReschedule")
                && a.TargetId == finalPo.SupplyRecordId && a.Status == "Assigned"));
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }
}

/// <summary>
/// Cô lập hoàn toàn pool QC (chỉ 1 QC có xung đột lợi ích với vựa + 1 QC hợp lệ duy nhất) để chứng minh Q03.
/// </summary>
[Trait("Category", "Database")]
public sealed class SingleSupplierV2SlotCollisionTests(SingleSupplierV2Fixture f) : IClassFixture<SingleSupplierV2Fixture>
{
    [Fact]
    public async Task Q03_same_slot_collision_excludes_conflicted_qc_and_raises_waiting_for_qc_alert()
    {
        var sharedSupplierId = await SingleSupplierV2ScheduleTests.CreateSupplierAsync(f, $"Vựa Chung Q03 {f.Next()}");
        var qcFreeId = await f.CreateUserAsync("QC Hop Le", Roles.QcInspector);
        var qcConflictId = await f.CreateUserAsync("QC Xung Dot", Roles.QcInspector);

        // Gắn QC xung đột với bên liên quan của Vựa Chung Q03
        await using (var db = f.OpenDb())
        {
            var now = f.Clock.GetUtcNow();
            var conflictUser = await db.AppUsers.SingleAsync(u => u.UserId == qcConflictId);
            long qcPartyId;
            if (conflictUser.PartyId is { } existingPartyId)
            {
                qcPartyId = existingPartyId;
            }
            else
            {
                var p = new Party
                {
                    LegalName = "Cá nhân QC Xung Dot",
                    PartyType = "Individual",
                    VerificationStatus = "Verified",
                    VerifiedAt = now,
                    RegisteredAt = now,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.Parties.Add(p);
                await db.SaveChangesAsync();
                conflictUser.PartyId = p.PartyId;
                await db.SaveChangesAsync();
                qcPartyId = p.PartyId;
            }
            db.RelatedParties.Add(new RelatedParty
            {
                PartyId = sharedSupplierId,
                FullName = "Người nhà QC Xung Dot",
                Relation = "Family",
                IdNumberDigest = $"DIGEST-{Guid.NewGuid():N}",
                IdNumberLast4 = "9999",
                LinkedPartyId = qcPartyId,
                CreatedAt = now,
            });
            await db.SaveChangesAsync();
        }

        // Lô 1 xác nhận khung S08_10 -> BẮT BUỘC chọn qcFreeId, KHÔNG BAO GIỜ chọn qcConflictId
        var b1 = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f, supplierId: sharedSupplierId);
        using var c1 = b1.Farmer.Client(f);
        var po1 = await Br15Fixture.Body(await Br15Fixture.PostJson(c1, $"/api/batches/{b1.Code}/procurement-orders/confirm", new
        {
            termsVersion = b1.TermsVersion,
            scheduledSlotCode = "S08_10",
            idempotencyKey = $"q03-1-{Guid.NewGuid():N}",
        }));
        Assert.Equal("PendingQcResponse", po1.GetProperty("scheduleStatus").GetString());
        await using (var dbCheck = f.OpenDb())
        {
            var po1Id = await dbCheck.ProcurementOrders.Where(p => p.BatchId == b1.BatchId).Select(p => p.SupplyRecordId).SingleAsync();
            var a1 = await dbCheck.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == po1Id && a.Status == "Assigned");
            Assert.Equal(qcFreeId, a1.QcUserId);
            Assert.NotEqual(qcConflictId, a1.QcUserId);
        }

        // Lô 2 đặt CÙNG ngày giao & CÙNG khung giờ S08_10 -> qcFreeId đang bận, qcConflictId bị loại -> WaitingForQc + Alert Admin
        var b2 = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f, supplierId: sharedSupplierId);
        using var c2 = b2.Farmer.Client(f);
        var po2 = await Br15Fixture.Body(await Br15Fixture.PostJson(c2, $"/api/batches/{b2.Code}/procurement-orders/confirm", new
        {
            termsVersion = b2.TermsVersion,
            scheduledSlotCode = "S08_10",
            idempotencyKey = $"q03-2-{Guid.NewGuid():N}",
        }));
        Assert.Equal("WaitingForQc", po2.GetProperty("scheduleStatus").GetString());

        await using (var dbCheck2 = f.OpenDb())
        {
            var po2Id = await dbCheck2.ProcurementOrders.Where(p => p.BatchId == b2.BatchId).Select(p => p.SupplyRecordId).SingleAsync();
            Assert.False(await dbCheck2.QcAssignments.AnyAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == po2Id && a.Status == "Assigned"));
            Assert.True(await dbCheck2.Alerts.AnyAsync(a => a.BatchId == b2.BatchId));
        }
    }
}

/// <summary>
/// Kiểm thử R02: đổi lịch khi đã Confirmed (giữ lịch cũ khi hết QC/từ chối/hết hạn/huỷ), giới hạn 2h, giới hạn 1 lần, retry-assign & no-op.
/// Cô lập pool QC đúng 2 người để kiểm soát chính xác trạng thái bận mọi khung giờ.
/// </summary>
[Trait("Category", "Database")]
public sealed class SingleSupplierV2RescheduleTests(SingleSupplierV2Fixture f) : IClassFixture<SingleSupplierV2Fixture>
{
    [Fact]
    public async Task R02_confirmed_reschedule_preserves_old_schedule_enforces_rules_and_idempotency()
    {
        var qc1 = await f.CreateUserAsync("QC R02-1", Roles.QcInspector);
        var qc2 = await f.CreateUserAsync("QC R02-2", Roles.QcInspector);
        var savedClock = f.Clock.GetUtcNow();
        try
        {
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero));
            var b1 = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f);
            using var c1 = b1.Farmer.Client(f);
            var po1 = await Br15Fixture.Body(await Br15Fixture.PostJson(c1, $"/api/batches/{b1.Code}/procurement-orders/confirm", new
            {
                termsVersion = b1.TermsVersion,
                scheduledSlotCode = "S08_10",
                idempotencyKey = $"r02-1-{Guid.NewGuid():N}",
            }));
            var po1No = po1.GetProperty("poNo").GetString()!;
            var schedDateStr = po1.GetProperty("scheduledDate").GetString()!;
            var schedDate = DateOnly.Parse(schedDateStr);
            var ver1 = po1.GetProperty("scheduleVersion").GetInt32();

            // 1) Bấm lưu đúng (date, slot) hiện tại -> no-op, giữ nguyên scheduleVersion
            var sameSave = await Br15Fixture.Body(await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S08_10",
                expectedScheduleVersion = ver1,
            }));
            Assert.Equal(ver1, sameSave.GetProperty("scheduleVersion").GetInt32());

            // 2) Đổi SiteId khác -> chặn (sourcing.schedule_site_immutable)
            long secondSiteId;
            await using (var dbSite = f.OpenDb())
            {
                var curSiteId = await dbSite.ProcurementOrders.Where(p => p.PoNo == po1No).Select(p => p.ScheduleSiteId!.Value).SingleAsync();
                var opPartyId = await dbSite.PartySites.Where(s => s.PartyRecordId == curSiteId).Select(s => s.PartyId).SingleAsync();
                var site2 = new PartySite
                {
                    PartyId = opPartyId,
                    SiteCode = $"SITE-{Guid.NewGuid():N}"[..16],
                    Name = "Trại phụ",
                    AddressLine = "Cà Mau",
                    SiteType = "Farm",
                    IsDefault = false,
                    Status = "Active",
                    CreatedAt = f.Clock.GetUtcNow(),
                    UpdatedAt = f.Clock.GetUtcNow(),
                };
                dbSite.PartySites.Add(site2);
                await dbSite.SaveChangesAsync();
                secondSiteId = site2.PartyRecordId;
            }
            var siteChangeErr = await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S10_12",
                siteId = secondSiteId,
                expectedScheduleVersion = ver1,
            });
            Assert.Equal("sourcing.schedule_site_immutable", await Br15Fixture.ErrorCode(siteChangeErr));

            // QC1/được phân chấp nhận lịch ban đầu -> Confirmed
            long po1Id, a1Id, a1QcId;
            await using (var db = f.OpenDb())
            {
                po1Id = await db.ProcurementOrders.Where(p => p.PoNo == po1No).Select(p => p.SupplyRecordId).SingleAsync();
                var a1 = await db.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == po1Id && a.Status == "Assigned");
                a1Id = a1.QcRecordId;
                a1QcId = a1.QcUserId;
            }
            using var qcAssignedClient = f.Client(a1QcId, Roles.QcInspector);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcAssignedClient, $"/api/qc/assignments/{a1Id}/respond", new
            {
                decision = "Accept",
                scheduleVersion = ver1,
            }));

            // 3) Làm đầy khung S10_12 bằng 2 đơn khác -> po3 rơi WaitingForQc; po1 đổi sang S10_12 thất bại nhưng KHÔNG mất lịch Confirmed S08_10
            var b2 = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f);
            using var c2 = b2.Farmer.Client(f);
            await Br15Fixture.Body(await Br15Fixture.PostJson(c2, $"/api/batches/{b2.Code}/procurement-orders/confirm", new
            {
                termsVersion = b2.TermsVersion,
                scheduledSlotCode = "S10_12",
                idempotencyKey = $"r02-2-{Guid.NewGuid():N}",
            }));
            var b3 = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f);
            using var c3 = b3.Farmer.Client(f);
            var po3 = await Br15Fixture.Body(await Br15Fixture.PostJson(c3, $"/api/batches/{b3.Code}/procurement-orders/confirm", new
            {
                termsVersion = b3.TermsVersion,
                scheduledSlotCode = "S10_12",
                idempotencyKey = $"r02-3-{Guid.NewGuid():N}",
            }));
            var po3No = po3.GetProperty("poNo").GetString()!;
            // b2 dùng 1 QC, b3 dùng QC thứ 2 -> cả 2 QC đều bận ở S10_12; b4confirm vào S10_12 sẽ bị WaitingForQc
            var b4 = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f);
            using var c4 = b4.Farmer.Client(f);
            var po4 = await Br15Fixture.Body(await Br15Fixture.PostJson(c4, $"/api/batches/{b4.Code}/procurement-orders/confirm", new
            {
                termsVersion = b4.TermsVersion,
                scheduledSlotCode = "S10_12",
                idempotencyKey = $"r02-4-{Guid.NewGuid():N}",
            }));
            Assert.Equal("WaitingForQc", po4.GetProperty("scheduleStatus").GetString());
            var po4No = po4.GetProperty("poNo").GetString()!;

            var unavailableErr = await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S10_12",
                expectedScheduleVersion = ver1,
                reasonCode = "TransportDelayed",
            });
            Assert.Equal("sourcing.qc_slot_unavailable", await Br15Fixture.ErrorCode(unavailableErr));
            var checkPo1 = (await Br15Fixture.Body(await c1.GetAsync($"/api/batches/{b1.Code}/procurement-orders")))[0];
            Assert.Equal("Confirmed", checkPo1.GetProperty("scheduleStatus").GetString());
            Assert.Equal("S08_10", checkPo1.GetProperty("scheduledSlotCode").GetString());
            Assert.Equal(ver1, checkPo1.GetProperty("scheduleVersion").GetInt32());

            // Giải phóng 1 QC khỏi po3 -> retry-assign trên po4 đang WaitingForQc thành công
            await using (var dbFree = f.OpenDb())
            {
                var po3Id = await dbFree.ProcurementOrders.Where(p => p.PoNo == po3No).Select(p => p.SupplyRecordId).SingleAsync();
                await dbFree.QcAssignments.Where(a => a.TargetType == "ProcurementOrder" && a.TargetId == po3Id && a.Status == "Assigned")
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Cancelled"));
            }
            var retried = await Br15Fixture.Body(await Br15Fixture.PostJson(c4, $"/api/procurement-orders/{po4No}/schedule/retry-assign", new { }));
            Assert.Equal("PendingQcResponse", retried.GetProperty("scheduleStatus").GetString());

            // 4) Kiểm tra mốc cận giờ (< 2h), đang diễn ra, và quá giờ bắt đầu
            f.Clock.SetUtcNow(new DateTimeOffset(schedDate.ToDateTime(new TimeOnly(6, 1)), TimeSpan.FromHours(7)).ToUniversalTime()); // 1h59m trước 08:00
            var tooClose = await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = ver1,
                reasonCode = "TransportDelayed",
            });
            Assert.Equal("sourcing.schedule_lead_time_required", await Br15Fixture.ErrorCode(tooClose));

            f.Clock.SetUtcNow(new DateTimeOffset(schedDate.ToDateTime(new TimeOnly(8, 10)), TimeSpan.FromHours(7)).ToUniversalTime()); // Đang trong ca S08_10
            var ongoingErr = await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = ver1,
                reasonCode = "TransportDelayed",
            });
            Assert.Equal("sourcing.schedule_already_started", await Br15Fixture.ErrorCode(ongoingErr));

            var pastSlotErr = await Br15Fixture.PostJson(c4, $"/api/procurement-orders/{po4No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S08_10",
                expectedScheduleVersion = retried.GetProperty("scheduleVersion").GetInt32(),
            });
            Assert.Equal("sourcing.schedule_in_past", await Br15Fixture.ErrorCode(pastSlotErr));

            // Quay lại trước 2h: đề nghị đổi sang S14_16 (idempotent), thử Decline, CancelPending, Expire, rồi Accept
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero));
            var idemKey1 = $"r02-prop1-{Guid.NewGuid():N}";
            using var reqProp = new HttpRequestMessage(HttpMethod.Post, $"/api/procurement-orders/{po1No}/schedule")
            {
                Content = JsonContent.Create(new { scheduledDate = schedDateStr, scheduledSlotCode = "S14_16", expectedScheduleVersion = ver1, reasonCode = "TransportDelayed" }, options: Br15Fixture.Json),
                Headers = { { "Idempotency-Key", idemKey1 } },
            };
            var propRes1 = await Br15Fixture.Body(await c1.SendAsync(reqProp));
            Assert.Equal("Confirmed", propRes1.GetProperty("scheduleStatus").GetString());
            Assert.Equal("PendingQcResponse", propRes1.GetProperty("pendingScheduleStatus").GetString());
            Assert.Equal("S14_16", propRes1.GetProperty("pendingScheduleSlotCode").GetString());

            // Gửi lặp cùng Idempotency-Key -> idempotent
            using var reqPropDup = new HttpRequestMessage(HttpMethod.Post, $"/api/procurement-orders/{po1No}/schedule")
            {
                Content = JsonContent.Create(new { scheduledDate = schedDateStr, scheduledSlotCode = "S14_16", expectedScheduleVersion = ver1, reasonCode = "TransportDelayed" }, options: Br15Fixture.Json),
                Headers = { { "Idempotency-Key", idemKey1 } },
            };
            var propResDup = await Br15Fixture.Body(await c1.SendAsync(reqPropDup));
            Assert.Equal("PendingQcResponse", propResDup.GetProperty("pendingScheduleStatus").GetString());

            // QC từ chối đề nghị -> lịch cũ Confirmed S08_10 vẫn còn nguyên
            long reschedAssignId, reschedQcId;
            await using (var dbP = f.OpenDb())
            {
                var pAssign = await dbP.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrderReschedule" && a.TargetId == po1Id && a.Status == "Assigned");
                reschedAssignId = pAssign.QcRecordId;
                reschedQcId = pAssign.QcUserId;
            }
            using var qcProp1 = f.Client(reschedQcId, Roles.QcInspector);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qcProp1, $"/api/qc/assignments/{reschedAssignId}/respond", new
            {
                decision = "Decline",
                scheduleVersion = ver1,
                reason = "Không kịp qua chiều",
            }));
            var afterDecline = (await Br15Fixture.Body(await c1.GetAsync($"/api/batches/{b1.Code}/procurement-orders")))[0];
            Assert.Equal("Confirmed", afterDecline.GetProperty("scheduleStatus").GetString());
            Assert.Equal("S08_10", afterDecline.GetProperty("scheduledSlotCode").GetString());

            // Đề nghị lại sang S16_18 rồi Trại tự huỷ (cancel-pending)
            await Br15Fixture.Body(await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S16_18",
                expectedScheduleVersion = ver1,
                reasonCode = "FarmNotReady",
            }));
            var afterCancelPending = await Br15Fixture.Body(await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule/cancel-pending", new { }));
            Assert.Equal("Confirmed", afterCancelPending.GetProperty("scheduleStatus").GetString());
            Assert.Equal("Cancelled", afterCancelPending.GetProperty("pendingScheduleStatus").GetString());

            // Đề nghị lại sang S16_18 rồi cho hết hạn trước giờ hẹn -> timeout job đánh Expired, giữ lịch cũ
            var propExpire = await Br15Fixture.Body(await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S16_18",
                expectedScheduleVersion = ver1,
                reasonCode = "Other",
                reason = "Xe gặp mưa lớn",
            }));
            var expAt = propExpire.GetProperty("pendingScheduleExpiresAt").GetDateTimeOffset();
            f.Clock.SetUtcNow(expAt.AddMinutes(1));
            await using (var scope = f.Factory.Services.CreateAsyncScope())
                await scope.ServiceProvider.GetRequiredService<Features.Sourcing.GoodsReceiptTimeoutService>().RunAsync();
            var afterExpire = (await Br15Fixture.Body(await c1.GetAsync($"/api/batches/{b1.Code}/procurement-orders")))[0];
            Assert.Equal("Confirmed", afterExpire.GetProperty("scheduleStatus").GetString());
            Assert.Equal("Expired", afterExpire.GetProperty("pendingScheduleStatus").GetString());

            // Reset giờ, đề nghị lại sang S16_18 -> QC Accept -> S16_18 thành Confirmed, OperatorRescheduleCount == 1 -> lần 2 bị chặn
            f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 1, 0, 0, TimeSpan.Zero));
            await Br15Fixture.Body(await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S16_18",
                expectedScheduleVersion = ver1,
                reasonCode = "SupplierRescheduled",
            }));
            long finalPropAssignId, finalPropQcId;
            await using (var dbAcc = f.OpenDb())
            {
                var pAcc = await dbAcc.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrderReschedule" && a.TargetId == po1Id && a.Status == "Assigned");
                finalPropAssignId = pAcc.QcRecordId;
                finalPropQcId = pAcc.QcUserId;
            }
            using var qcAcceptClient = f.Client(finalPropQcId, Roles.QcInspector);
            var accepted = await Br15Fixture.Body(await Br15Fixture.PostJson(qcAcceptClient, $"/api/qc/assignments/{finalPropAssignId}/respond", new
            {
                decision = "Accept",
                scheduleVersion = ver1,
            }));
            Assert.Equal("Confirmed", accepted.GetProperty("scheduleStatus").GetString());
            var verNew = accepted.GetProperty("scheduleVersion").GetInt32();
            Assert.True(verNew > ver1);

            var secondReschedErr = await Br15Fixture.PostJson(c1, $"/api/procurement-orders/{po1No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = verNew,
                reasonCode = "TransportDelayed",
            });
            Assert.Equal("sourcing.schedule_reschedule_limit_reached", await Br15Fixture.ErrorCode(secondReschedErr));

            // QC check-in vào S16_18 -> chặn không cho kiểm tra đổi sau check-in trên đơn khác (dùng b2)
            var po2 = (await Br15Fixture.Body(await c2.GetAsync($"/api/batches/{b2.Code}/procurement-orders")))[0];
            var po2No = po2.GetProperty("poNo").GetString()!;
            long a2Id, a2Qc;
            await using (var db2 = f.OpenDb())
            {
                var po2Id = await db2.ProcurementOrders.Where(p => p.PoNo == po2No).Select(p => p.SupplyRecordId).SingleAsync();
                var a2 = await db2.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == po2Id && a.Status == "Assigned");
                a2Id = a2.QcRecordId;
                a2Qc = a2.QcUserId;
            }
            using var qc2Client = f.Client(a2Qc, Roles.QcInspector);
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc2Client, $"/api/qc/assignments/{a2Id}/respond", new { decision = "Accept", scheduleVersion = po2.GetProperty("scheduleVersion").GetInt32() }));
            var po2Date = DateOnly.Parse(po2.GetProperty("scheduledDate").GetString()!);
            var po2SlotStart = CrabShare.Api.Features.Quality.QcScheduleSlots.StartTimeVn(po2Date, po2.GetProperty("scheduledSlotCode").GetString()!)!.Value;
            f.Clock.SetUtcNow(po2SlotStart.AddMinutes(-10));
            await Br15Fixture.Body(await Br15Fixture.PostJson(qc2Client, $"/api/qc/assignments/{a2Id}/check-in", new { }));
            var afterArrivedErr = await Br15Fixture.PostJson(c2, $"/api/procurement-orders/{po2No}/schedule", new
            {
                scheduledDate = schedDateStr,
                scheduledSlotCode = "S14_16",
                expectedScheduleVersion = po2.GetProperty("scheduleVersion").GetInt32(),
                reasonCode = "TransportDelayed",
            });
            Assert.Equal("sourcing.qc_already_arrived", await Br15Fixture.ErrorCode(afterArrivedErr));
        }
        finally
        {
            f.Clock.SetUtcNow(savedClock);
        }
    }
}

/// <summary>
/// Kiểm thử R05: 2 trại cùng đặt 1 QC cuối cùng cho cùng khung giờ đồng thời -> chỉ 1 đơn được gán QC, không double-book.
/// </summary>
[Trait("Category", "Database")]
public sealed class SingleSupplierV2SlotRaceTests(SingleSupplierV2Fixture f) : IClassFixture<SingleSupplierV2Fixture>
{
    [Fact]
    public async Task R05_two_farms_concurrent_confirm_last_qc_never_double_books()
    {
        var soleQcId = await f.CreateUserAsync("QC Duy Nhat R05", Roles.QcInspector);
        var b1 = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f);
        var b2 = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f);
        using var c1 = b1.Farmer.Client(f);
        using var c2 = b2.Farmer.Client(f);

        using var req1 = new HttpRequestMessage(HttpMethod.Post, $"/api/batches/{b1.Code}/procurement-orders/confirm")
        {
            Content = JsonContent.Create(new { termsVersion = b1.TermsVersion, scheduledSlotCode = "S10_12", idempotencyKey = $"r05-1-{Guid.NewGuid():N}" }, options: Br15Fixture.Json),
        };
        using var req2 = new HttpRequestMessage(HttpMethod.Post, $"/api/batches/{b2.Code}/procurement-orders/confirm")
        {
            Content = JsonContent.Create(new { termsVersion = b2.TermsVersion, scheduledSlotCode = "S10_12", idempotencyKey = $"r05-2-{Guid.NewGuid():N}" }, options: Br15Fixture.Json),
        };

        var responses = await Task.WhenAll(c1.SendAsync(req1), c2.SendAsync(req2));
        Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode, $"Status {r.StatusCode}"));

        var body1 = await Br15Fixture.Body(responses[0]);
        var body2 = await Br15Fixture.Body(responses[1]);
        var statuses = new[] { body1.GetProperty("scheduleStatus").GetString(), body2.GetProperty("scheduleStatus").GetString() };
        Assert.Contains("PendingQcResponse", statuses);
        Assert.Contains("WaitingForQc", statuses);

        await using var db = f.OpenDb();
        var activeCount = await db.QcAssignments.CountAsync(a => a.QcUserId == soleQcId && a.TargetType == "ProcurementOrder" && a.Status == "Assigned");
        Assert.Equal(1, activeCount);
    }
}
