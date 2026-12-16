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
public sealed class SingleSupplierV2ScheduleTests(SingleSupplierV2Fixture f) : IClassFixture<SingleSupplierV2Fixture>
{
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
            inputWeightBracketId = "350-450",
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
        var rescheduled = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/schedule", new
        {
            scheduledDate = rescheduleDate,
            scheduledSlotCode = "S14_16",
            reason = "Đổi sang buổi chiều theo xe hàng",
        }));
        var ver2 = rescheduled.GetProperty("scheduleVersion").GetInt32();
        Assert.True(ver2 > a1.ScheduleVersion);

        await using (var db2 = f.OpenDb())
        {
            var a2 = await db2.QcAssignments.AsNoTracking().SingleAsync(a => a.TargetType == "ProcurementOrder" && a.TargetId == poId && a.Status == "Assigned");
            secondQcId = a2.QcUserId;
            using var qc2Client = f.Client(secondQcId, Roles.QcInspector);
            var accepted = await Br15Fixture.Body(await Br15Fixture.PostJson(qc2Client, $"/api/qc/assignments/{a2.QcRecordId}/respond", new
            {
                decision = "Accept",
                scheduleVersion = ver2,
            }));
            Assert.Equal("Confirmed", accepted.GetProperty("scheduleStatus").GetString());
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
