using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Features.Auth;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests;

[Trait("Category", "Database")]
public class BoxesTests(OperatorDatabaseFixture fixture, Xunit.Abstractions.ITestOutputHelper output) : IClassFixture<OperatorDatabaseFixture>
{
    private async Task<HttpClient> Owner(int capacity = 1200)
    {
        var client = fixture.Factory.CreateClient();
        var registered = await client.PostAsJsonAsync("/api/auth/register", new
        { email = $"{Guid.NewGuid():N}@test.local", password = "Test-password-123", fullName = "Boxes test", phone = $"09{Random.Shared.NextInt64(10000000, 99999999)}", role = "Customer" });
        registered.EnsureSuccessStatusCode();
        var auth = (await registered.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var created = await client.PostAsJsonAsync("/api/operators", new
        {
            partyType = "Household",
            legalName = "Hộ nuôi VI03",
            taxCode = Random.Shared.NextInt64(100000000000, 999999999999).ToString(),
            businessRegNo = $"61A8{Random.Shared.Next(100000, 999999)}",
            farmAddress = "Cà Mau",
        });
        created.EnsureSuccessStatusCode();
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("operatorId").GetInt64();
        await using var db = fixture.OpenDb();
        await db.Operators.Where(o => o.OperatorId == id).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, "Approved").SetProperty(o => o.ApprovedSlotCapacity, capacity));
        // Registering a farm grants OperatorMember in DB; refresh the original Customer JWT for GET.
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = auth.User.Email, password = "Test-password-123" });
        login.EnsureSuccessStatusCode();
        auth = (await login.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    [Fact]
    public async Task Range_creates_1200_padded_boxes_under_two_seconds_and_enforces_capacity()
    {
        using var client = await Owner();
        // Warm application and DB connection before measuring the operation.
        (await client.GetAsync("/api/boxes")).EnsureSuccessStatusCode();
        var watch = Stopwatch.StartNew();
        var response = await client.PostAsJsonAsync("/api/boxes/range", new { from = 1, to = 1200, width = 4 });
        watch.Stop();
        output.WriteLine($"POST /api/boxes/range: 1200 boxes in {watch.Elapsed.TotalMilliseconds:F0} ms");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"1200 boxes took {watch.Elapsed.TotalMilliseconds:F0} ms");
        var page = await client.GetFromJsonAsync<JsonElement>("/api/boxes?pageSize=100");
        Assert.Equal(1200, page.GetProperty("total").GetInt32());
        Assert.Equal("0001", page.GetProperty("items")[0].GetProperty("slotCode").GetString());
        var last = await client.GetFromJsonAsync<JsonElement>("/api/boxes?search=1200");
        Assert.Single(last.GetProperty("items").EnumerateArray());
        var excess = await client.PostAsJsonAsync("/api/boxes", new { slotCode = "1201" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, excess.StatusCode);
        Assert.Equal("box.over_capacity", (await excess.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Single_box_layout_status_filter_and_tenant_isolation()
    {
        using var client = await Owner(5);
        var created = await client.PostAsJsonAsync("/api/boxes", new { slotCode = " A01 ", rowCode = "A", rackNo = 1, tierNo = 2, columnNo = 3 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(2, (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tierNo").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/api/boxes/A01", new { status = "Maintenance" })).StatusCode);
        var maintenance = await client.GetFromJsonAsync<JsonElement>("/api/boxes?status=Maintenance&search=A0");
        Assert.Equal(1, maintenance.GetProperty("total").GetInt32());
        using var other = await Owner();
        Assert.Equal(0, (await other.GetFromJsonAsync<JsonElement>("/api/boxes")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await other.PatchAsJsonAsync("/api/boxes/A01", new { status = "Available" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync("/api/boxes/A01", new { status = "Available" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/boxes", new { slotCode = "A01" })).StatusCode);
    }

    [Fact]
    public async Task Invalid_inputs_and_overlapping_range_do_not_partially_insert()
    {
        using var client = await Owner(10);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/boxes/range", new { from = 4, to = 1, width = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/boxes", new { slotCode = " ", rackNo = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/boxes?status=Unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/boxes?page=0")).StatusCode);
        (await client.PostAsJsonAsync("/api/boxes/range", new { from = 1, to = 3, width = 4 })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/boxes/range", new { from = 3, to = 5, width = 4 })).StatusCode);
        Assert.Equal(3, (await client.GetFromJsonAsync<JsonElement>("/api/boxes")).GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PatchAsJsonAsync("/api/boxes/0001", new { status = "Occupied" })).StatusCode);
    }

    [Fact]
    public async Task Concurrent_creates_cannot_exceed_capacity()
    {
        using var client = await Owner(1);
        var results = await Task.WhenAll(client.PostAsJsonAsync("/api/boxes", new { slotCode = "A" }), client.PostAsJsonAsync("/api/boxes", new { slotCode = "B" }));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.UnprocessableEntity);
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/boxes")).GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Occupied_box_cannot_enter_maintenance()
    {
        using var client = await Owner(1);
        (await client.PostAsJsonAsync("/api/boxes", new { slotCode = "occupied-test" })).EnsureSuccessStatusCode();
        await using var db = fixture.OpenDb();
        await db.PhysicalSlots.Where(b => b.SlotCode == "occupied-test").ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Occupied"));
        var response = await client.PatchAsJsonAsync("/api/boxes/occupied-test", new { status = "Maintenance" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("box.in_use", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal("Occupied", (await client.GetFromJsonAsync<JsonElement>("/api/boxes")).GetProperty("items")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Concurrent_ranges_and_single_create_share_the_capacity_limit()
    {
        using var client = await Owner(10);
        var results = await Task.WhenAll(
            client.PostAsJsonAsync("/api/boxes/range", new { from = 1, to = 10, width = 4 }),
            client.PostAsJsonAsync("/api/boxes/range", new { from = 11, to = 20, width = 4 }),
            client.PostAsJsonAsync("/api/boxes", new { slotCode = "single" }));
        Assert.Contains(results, r => r.StatusCode == HttpStatusCode.Created);
        foreach (var response in results)
        {
            Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.UnprocessableEntity,
                await response.Content.ReadAsStringAsync());
            if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
                Assert.Equal("box.over_capacity", (await response.Content.ReadFromJsonAsync<JsonElement>())!.GetProperty("code").GetString());
        }
        var total = (await client.GetFromJsonAsync<JsonElement>("/api/boxes")).GetProperty("total").GetInt32();
        Assert.True(total is 1 or 10);
    }

    [Fact]
    public async Task Duplicate_at_end_of_range_leaves_no_earlier_boxes()
    {
        using var client = await Owner(10);
        (await client.PostAsJsonAsync("/api/boxes", new { slotCode = "0005" })).EnsureSuccessStatusCode();
        var response = await client.PostAsJsonAsync("/api/boxes/range", new { from = 1, to = 5, width = 4 });
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("box.duplicate", (await response.Content.ReadFromJsonAsync<JsonElement>())!.GetProperty("code").GetString());
        var page = await client.GetFromJsonAsync<JsonElement>("/api/boxes");
        Assert.Equal(1, page.GetProperty("total").GetInt32());
        Assert.Equal("0005", page.GetProperty("items")[0].GetProperty("slotCode").GetString());
    }

    [Theory]
    [InlineData(0, 1, 4)]
    [InlineData(1, 0, 4)]
    [InlineData(1, 1, 0)]
    [InlineData(1, 1, 31)]
    public async Task Invalid_range_boundaries_return_400_without_writes(int from, int to, int width)
    {
        using var client = await Owner(10);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/boxes/range", new { from, to, width })).StatusCode);
        Assert.Equal(0, (await client.GetFromJsonAsync<JsonElement>("/api/boxes")).GetProperty("total").GetInt32());
    }

    [Theory]
    [InlineData(1, "2147483647")]
    [InlineData(30, "000000000000000000002147483647")]
    public async Task Range_handles_maximum_integer_without_truncating_or_overflowing(int width, string expectedCode)
    {
        using var client = await Owner(1);
        var response = await client.PostAsJsonAsync("/api/boxes/range", new { from = int.MaxValue, to = int.MaxValue, width });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<JsonElement>())!;
        Assert.Equal(1, result.GetProperty("created").GetInt32());
        Assert.Equal(expectedCode, result.GetProperty("from").GetString());
        Assert.Equal(expectedCode, result.GetProperty("to").GetString());
        Assert.Equal(expectedCode, (await client.GetFromJsonAsync<JsonElement>("/api/boxes")).GetProperty("items")[0].GetProperty("slotCode").GetString());
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("Suspended")]
    public async Task Unapproved_operator_cannot_create_or_change_boxes(string status)
    {
        using var client = await Owner(10);
        (await client.PostAsJsonAsync("/api/boxes", new { slotCode = "A" })).EnsureSuccessStatusCode();
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter);
        var userId = long.Parse(token.Subject);
        await using var db = fixture.OpenDb();
        var operatorId = await db.OperatorMembers.Where(m => m.UserId == userId).Select(m => m.OperatorId).SingleAsync();
        await db.Operators.Where(o => o.OperatorId == operatorId).ExecuteUpdateAsync(s => s.SetProperty(o => o.Status, status));
        var results = new[] {
            await client.PostAsJsonAsync("/api/boxes", new { slotCode = "B" }),
            await client.PostAsJsonAsync("/api/boxes/range", new { from = 1, to = 2, width = 4 }),
            await client.PatchAsJsonAsync("/api/boxes/A", new { status = "Maintenance" })
        };
        foreach (var response in results)
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal("box.operator_not_approved", (await response.Content.ReadFromJsonAsync<JsonElement>())!.GetProperty("code").GetString());
        }
        var page = await client.GetFromJsonAsync<JsonElement>("/api/boxes");
        Assert.Equal(1, page.GetProperty("total").GetInt32());
        Assert.Equal("Available", page.GetProperty("items")[0].GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Existing_token_cannot_bypass_locked_account_or_revoked_role(bool lockAccount)
    {
        using var client = await Owner(10);
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter);
        var userId = long.Parse(token.Subject);
        await using var db = fixture.OpenDb();
        if (lockAccount)
            await db.AppUsers.Where(u => u.UserId == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, "Locked"));
        else
            await db.AppUserRoles.Where(r => r.UserId == userId && r.RoleCode == "OperatorMember").ExecuteDeleteAsync();
        // Locked accounts are rejected by JWT validation before reaching BoxService.
        var expected = lockAccount ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden;
        Assert.Equal(expected, (await client.GetAsync("/api/boxes")).StatusCode);
        Assert.Equal(expected, (await client.PostAsJsonAsync("/api/boxes", new { slotCode = "A" })).StatusCode);
        Assert.Equal(expected, (await client.PostAsJsonAsync("/api/boxes/range", new { from = 1, to = 2, width = 4 })).StatusCode);
        Assert.Equal(expected, (await client.PatchAsJsonAsync("/api/boxes/A", new { status = "Maintenance" })).StatusCode);
    }

    [Fact]
    public async Task Removed_membership_is_rejected_on_every_box_route()
    {
        using var client = await Owner(1);
        var token = new System.IdentityModel.Tokens.Jwt.JwtSecurityTokenHandler().ReadJwtToken(client.DefaultRequestHeaders.Authorization!.Parameter);
        var userId = long.Parse(token.Subject);
        await using var db = fixture.OpenDb();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/boxes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/operator/contracts")).StatusCode);
        await db.OperatorMembers.Where(m => m.UserId == userId).ExecuteDeleteAsync();
        // Trang chỉ dựa vào operator_id trong token cũng phải chặn: claim bị bỏ ngay khi xác thực.
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/operator/contracts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/boxes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/boxes", new { slotCode = "A" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/boxes/range", new { from = 1, to = 1, width = 4 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PatchAsJsonAsync("/api/boxes/A", new { status = "Maintenance" })).StatusCode);
    }

    [Fact]
    public async Task Range_assigns_rack_tier_and_column_for_two_racks_of_twenty_boxes()
    {
        using var client = await Owner(40);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/boxes/range", new { from = 1, to = 20, width = 4, rackNo = 1, columnsPerTier = 10 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/boxes/range", new { from = 21, to = 40, width = 4, rackNo = 2, columnsPerTier = 10 })).StatusCode);
        var page = await client.GetFromJsonAsync<JsonElement>("/api/boxes?pageSize=100");
        Assert.Equal(40, page.GetProperty("total").GetInt32());
        var items = page.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(1, items[0].GetProperty("rackNo").GetInt32());
        Assert.Equal(1, items[0].GetProperty("tierNo").GetInt32());
        Assert.Equal(1, items[0].GetProperty("columnNo").GetInt32());
        Assert.Equal(2, items[39].GetProperty("rackNo").GetInt32());
        Assert.Equal(2, items[39].GetProperty("tierNo").GetInt32());
        Assert.Equal(10, items[39].GetProperty("columnNo").GetInt32());
    }

    [Fact]
    public async Task Wizard_creates_300_boxes_with_coordinates_and_blocks_silent_overwrite_and_occupied_replace()
    {
        using var client = await Owner(1200);
        var rows = new[] { "A", "B", "C", "D" }.Select(r => new
        {
            rowCode = r, rackCount = 3, startRackNo = 1, tiersPerRack = 5, columnsPerTier = 5
        }).ToArray();

        var created = await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Create",
            rows,
            autoNumber = new { startFrom = 1, width = 4, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var createdBody = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(300, createdBody.GetProperty("created").GetInt32());
        Assert.Equal(300, createdBody.GetProperty("total").GetInt32());

        var layout = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        var stats = layout.GetProperty("stats");
        Assert.Equal(300, stats.GetProperty("total").GetInt32());
        Assert.Equal(300, stats.GetProperty("numbered").GetInt32());
        Assert.Equal(0, stats.GetProperty("unnumbered").GetInt32());
        Assert.Equal(300, stats.GetProperty("available").GetInt32());
        var layoutVersion = layout.GetProperty("layoutVersion").GetString();

        // Không được ghi đè âm thầm khi trại đã có hộp.
        var silent = await client.PostAsJsonAsync("/api/boxes/wizard", new { mode = "Create", rows });
        Assert.Equal(HttpStatusCode.Conflict, silent.StatusCode);
        Assert.Equal("box.layout_exists", (await silent.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // Khi có hộp đang nuôi cua, Replace phải chặn và nêu rõ hộp đang nuôi.
        await using (var db = fixture.OpenDb())
            await db.PhysicalSlots.Where(s => s.SlotCode == "0001").ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Occupied"));

        var blockedReplace = await client.PostAsJsonAsync("/api/boxes/wizard", new { mode = "Replace", rows });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blockedReplace.StatusCode);
        var err = await blockedReplace.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("box.occupied_cannot_replace", err.GetProperty("code").GetString());
        Assert.Contains("0001", err.GetProperty("detail").GetString());

        // Giải phóng hộp rồi thay thế bằng ô chưa đánh số.
        await using (var db = fixture.OpenDb())
            await db.PhysicalSlots.Where(s => s.SlotCode == "0001").ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Available"));

        var replaced = await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Replace",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 2, columnsPerTier = 3 } },
            expectedLayoutVersion = layoutVersion,
        });
        Assert.Equal(HttpStatusCode.Created, replaced.StatusCode);
        var afterReplace = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        Assert.Equal(6, afterReplace.GetProperty("stats").GetProperty("total").GetInt32());
        Assert.Equal(6, afterReplace.GetProperty("stats").GetProperty("unnumbered").GetInt32());
    }

    [Fact]
    public async Task Bulk_update_renumbers_shifts_without_unique_collision_blocks_duplicates_and_protects_occupied_boxes()
    {
        using var client = await Owner(20);
        await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 1, columnsPerTier = 5 } },
            autoNumber = new { startFrom = 1, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });
        var layout = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        var version = layout.GetProperty("layoutVersion").GetString();
        var items = layout.GetProperty("items").EnumerateArray().ToList();
        var ids = items.Select(x => x.GetProperty("slotId").GetInt64()).ToArray();

        // Dịch toàn bộ dãy [1,2,3,4,5] -> [2,3,4,5,6] trong một request phải thành công mà không vướng ux_slot_code.
        var shift = await client.PatchAsJsonAsync("/api/boxes/bulk", new
        {
            expectedLayoutVersion = version,
            updates = ids.Select((id, i) => new { slotId = id, updateSlotCode = true, slotCode = (i + 2).ToString() }).ToArray(),
        });
        Assert.Equal(HttpStatusCode.OK, shift.StatusCode);
        version = (await shift.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("layoutVersion").GetString();

        // Phiên bản cũ (stale) bị chặn bởi optimistic concurrency.
        var stale = await client.PatchAsJsonAsync("/api/boxes/bulk", new
        {
            expectedLayoutVersion = "stale:0",
            updates = new[] { new { slotId = ids[0], updateSlotCode = false, status = "Maintenance" } },
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("box.concurrency_conflict", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // Trùng số hộp trong cùng trại bị chặn (2 ô cùng nhận số "6").
        var dup = await client.PatchAsJsonAsync("/api/boxes/bulk", new
        {
            expectedLayoutVersion = version,
            updates = new[] { new { slotId = ids[0], updateSlotCode = true, slotCode = "6" } },
        });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal("box.duplicate", (await dup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // Đổi số hộp đang nuôi cua phải có confirmOccupiedRename = true.
        await using (var db = fixture.OpenDb())
            await db.PhysicalSlots.Where(s => s.SlotId == ids[0]).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Occupied"));

        var layout2 = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        version = layout2.GetProperty("layoutVersion").GetString();

        var needConfirm = await client.PatchAsJsonAsync("/api/boxes/bulk", new
        {
            expectedLayoutVersion = version,
            confirmOccupiedRename = false,
            updates = new[] { new { slotId = ids[0], updateSlotCode = true, slotCode = "99" } },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, needConfirm.StatusCode);
        Assert.Equal("box.occupied_rename_confirm", (await needConfirm.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        var confirmed = await client.PatchAsJsonAsync("/api/boxes/bulk", new
        {
            expectedLayoutVersion = version,
            confirmOccupiedRename = true,
            updates = new[] { new { slotId = ids[0], updateSlotCode = true, slotCode = "99" } },
        });
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
    }

    [Fact]
    public async Task Remove_boxes_blocks_occupied_slots_and_enforces_operator_isolation()
    {
        using var client = await Owner(20);
        await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 1, columnsPerTier = 3 } },
            autoNumber = new { startFrom = 1, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });
        var layout = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        var ids = layout.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("slotId").GetInt64()).ToArray();

        await using (var db = fixture.OpenDb())
            await db.PhysicalSlots.Where(s => s.SlotId == ids[0]).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Occupied"));

        var blocked = await client.PostAsJsonAsync("/api/boxes/remove", new { slotIds = ids });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        Assert.Equal("box.in_use", (await blocked.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // Operator khác không thao tác được trên ô của trại này.
        using var other = await Owner(10);
        var cross = await other.PostAsJsonAsync("/api/boxes/remove", new { slotIds = new[] { ids[1] } });
        Assert.Equal(HttpStatusCode.NotFound, cross.StatusCode);
        var crossPatch = await other.PatchAsJsonAsync("/api/boxes/bulk", new { updates = new[] { new { slotId = ids[1], updateSlotCode = false, status = "Maintenance" } } });
        Assert.Equal(HttpStatusCode.NotFound, crossPatch.StatusCode);

        // Xoá hai ô trống còn lại thành công.
        var removed = await client.PostAsJsonAsync("/api/boxes/remove", new { slotIds = new[] { ids[1], ids[2] } });
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(2, (await removed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("removed").GetInt32());
    }

    [Fact]
    public async Task Unnumbered_cells_do_not_leak_to_legacy_list()
    {
        using var client = await Owner(20);
        await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 1, columnsPerTier = 2 } },
        });

        var legacyPage = await client.GetFromJsonAsync<JsonElement>("/api/boxes");
        Assert.Equal(0, legacyPage.GetProperty("total").GetInt32());

        var layout = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        Assert.Equal(2, layout.GetProperty("stats").GetProperty("total").GetInt32());
        Assert.Equal(2, layout.GetProperty("stats").GetProperty("unnumbered").GetInt32());
        Assert.Equal(JsonValueKind.Null, layout.GetProperty("items")[0].GetProperty("slotCode").ValueKind);
    }

    [Fact]
    public async Task Wizard_sequential_racks_and_concurrent_add_returns_suggested_next_number()
    {
        using var client = await Owner(200);
        var rack1 = await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 5, columnsPerTier = 10, rackName = "Kệ 1" } },
            autoNumber = new { startFrom = 1, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });
        Assert.Equal(HttpStatusCode.Created, rack1.StatusCode);
        var v1 = (await rack1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("layoutVersion").GetString();

        var rack2 = await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Append",
            expectedLayoutVersion = v1,
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 2, tiersPerRack = 4, columnsPerTier = 8, rackName = "Kệ 2" } },
            autoNumber = new { startFrom = 51, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });
        Assert.Equal(HttpStatusCode.Created, rack2.StatusCode);

        var layout = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        Assert.Equal(82, layout.GetProperty("stats").GetProperty("total").GetInt32());
        var rack2Items = layout.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("rackNo").GetInt32() == 2).ToList();
        Assert.Equal(32, rack2Items.Count);
        Assert.All(rack2Items, x => Assert.Equal("Kệ 2", x.GetProperty("rackName").GetString()));

        // Mô phỏng người thứ hai mở modal cùng lúc (cùng layoutVersion cũ v1, cùng startFrom=51) -> 409 kèm gợi ý 83.
        var stale = await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Append",
            expectedLayoutVersion = v1,
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 3, tiersPerRack = 2, columnsPerTier = 2 } },
            autoNumber = new { startFrom = 51, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var staleBody = await stale.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("83", staleBody.GetProperty("detail").GetString());

        // Cố tình đặt số bắt đầu trùng không gửi expectedLayoutVersion -> 409 liệt kê số trùng + gợi ý 83.
        var dup = await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Append",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 3, tiersPerRack = 1, columnsPerTier = 3 } },
            autoNumber = new { startFrom = 50, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        var dupMsg = (await dup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("detail").GetString()!;
        Assert.Contains("50", dupMsg);
        Assert.Contains("51", dupMsg);
        Assert.Contains("83", dupMsg);
    }

    [Fact]
    public async Task Rename_and_resize_rack_succeed_when_empty_and_block_when_occupied()
    {
        using var client = await Owner(50);
        await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 2, columnsPerTier = 2, rackName = "Kệ 1" } },
            autoNumber = new { startFrom = 1, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });

        var rename = await client.PatchAsJsonAsync("/api/boxes/racks/rename", new
        {
            rowCode = "A",
            rackNo = 1,
            rackName = "Kệ Cua Thịt",
        });
        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);

        // Mở rộng 2x2 -> 2x3 (thêm 2 ô, tự đánh số nối tiếp 5, 6).
        var expand = await client.PostAsJsonAsync("/api/boxes/racks/resize", new
        {
            rowCode = "A",
            rackNo = 1,
            tiersPerRack = 2,
            columnsPerTier = 3,
        });
        Assert.Equal(HttpStatusCode.OK, expand.StatusCode);
        var expandBody = await expand.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, expandBody.GetProperty("created").GetInt32());
        Assert.Equal(6, expandBody.GetProperty("total").GetInt32());

        var layout = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        var codes = layout.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("slotCode").GetString()).OrderBy(x => x).ToArray();
        Assert.Equal(new[] { "1", "2", "3", "4", "5", "6" }, codes);
        Assert.All(layout.GetProperty("items").EnumerateArray(), x => Assert.Equal("Kệ Cua Thịt", x.GetProperty("rackName").GetString()));

        // Thu nhỏ về 1x2 -> còn 2 ô.
        var shrink = await client.PostAsJsonAsync("/api/boxes/racks/resize", new
        {
            rowCode = "A",
            rackNo = 1,
            tiersPerRack = 1,
            columnsPerTier = 2,
        });
        Assert.Equal(HttpStatusCode.OK, shrink.StatusCode);
        Assert.Equal(2, (await shrink.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("total").GetInt32());

        // Đánh dấu 1 ô Occupied -> sửa kích thước phải bị chặn và nêu rõ số hộp.
        var afterShrink = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        var occupiedSlot = afterShrink.GetProperty("items")[0];
        var occupiedId = occupiedSlot.GetProperty("slotId").GetInt64();
        var occupiedCode = occupiedSlot.GetProperty("slotCode").GetString()!;
        await using (var db = fixture.OpenDb())
            await db.PhysicalSlots.Where(s => s.SlotId == occupiedId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "Occupied"));

        var blocked = await client.PostAsJsonAsync("/api/boxes/racks/resize", new
        {
            rowCode = "A",
            rackNo = 1,
            tiersPerRack = 3,
            columnsPerTier = 3,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        var err = await blocked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("box.rack_occupied_cannot_resize", err.GetProperty("code").GetString());
        Assert.Contains(occupiedCode, err.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Assign_position_places_unpositioned_box_on_rack_and_blocks_duplicate_coordinate()
    {
        using var client = await Owner(20);
        await client.PostAsJsonAsync("/api/boxes", new { slotCode = "LE-01" });
        await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Append",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 1, columnsPerTier = 2, rackName = "Kệ 1" } },
            autoNumber = new { startFrom = 1, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "TopToBottom" },
        });
        var layout = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        var unposId = layout.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("slotCode").GetString() == "LE-01").GetProperty("slotId").GetInt64();

        // Gán vào tọa độ đang có hộp -> 409 Conflict.
        var clash = await client.PatchAsJsonAsync($"/api/boxes/{unposId}/position", new { rowCode = "A", rackNo = 1, tierNo = 1, columnNo = 1 });
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);

        // Gán vào cột kế tiếp trống -> 200 OK và kế thừa tên kệ.
        var ok = await client.PatchAsJsonAsync($"/api/boxes/{unposId}/position", new { rowCode = "A", rackNo = 1, tierNo = 1, columnNo = 3 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var updated = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        var placed = updated.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("slotId").GetInt64() == unposId);
        Assert.Equal("A", placed.GetProperty("rowCode").GetString());
        Assert.Equal(1, placed.GetProperty("rackNo").GetInt32());
        Assert.Equal(3, placed.GetProperty("columnNo").GetInt32());
        Assert.Equal("Kệ 1", placed.GetProperty("rackName").GetString());
    }

    [Theory]
    [InlineData(7, 1)] [InlineData(1, 11)] [InlineData(0, 1)]
    public async Task Wizard_and_resize_reject_racks_over_6_tiers_or_10_boxes_wide(int tiers, int columns)
    {
        using var client = await Owner(200);
        var response = await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = tiers, columnsPerTier = columns } },
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var resize = await client.PostAsJsonAsync("/api/boxes/racks/resize", new { rowCode = "A", rackNo = 1, tiersPerRack = tiers, columnsPerTier = columns });
        Assert.Equal(HttpStatusCode.BadRequest, resize.StatusCode);
    }

    [Fact]
    public async Task Full_size_rack_is_accepted_and_cannot_grow_but_older_larger_racks_keep_working()
    {
        using var client = await Owner(200);
        var full = await client.PostAsJsonAsync("/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 6, columnsPerTier = 10 } },
        });
        Assert.Equal(60, (await full.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32());

        var tierSeven = await client.PostAsJsonAsync("/api/boxes", new { slotCode = "900", rowCode = "A", rackNo = 1, tierNo = 7, columnNo = 1 });
        Assert.Equal("box.rack_too_large", (await tierSeven.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/boxes", new { slotCode = "901" })).StatusCode);
        var layout = await client.GetFromJsonAsync<JsonElement>("/api/boxes/layout");
        var looseId = layout.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("slotCode").GetString() == "901").GetProperty("slotId").GetInt64();
        var columnEleven = await client.PatchAsJsonAsync($"/api/boxes/{looseId}/position", new { rowCode = "A", rackNo = 1, tierNo = 1, columnNo = 11 });
        Assert.Equal("box.rack_too_large", (await columnEleven.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // Kệ dựng từ trước có 12 cột: ô còn trống trong khung cũ vẫn đặt hộp được.
        await using (var db = fixture.OpenDb())
        {
            var widest = layout.GetProperty("items").EnumerateArray().First(x => x.GetProperty("tierNo").ValueKind == JsonValueKind.Number
                && x.GetProperty("tierNo").GetInt32() == 1 && x.GetProperty("columnNo").GetInt32() == 10).GetProperty("slotId").GetInt64();
            await db.PhysicalSlots.Where(s => s.SlotId == widest).ExecuteUpdateAsync(s => s.SetProperty(b => b.ColumnNo, (short)12));
        }
        var inside = await client.PatchAsJsonAsync($"/api/boxes/{looseId}/position", new { rowCode = "A", rackNo = 1, tierNo = 1, columnNo = 11 });
        Assert.Equal(HttpStatusCode.OK, inside.StatusCode);
    }
}
