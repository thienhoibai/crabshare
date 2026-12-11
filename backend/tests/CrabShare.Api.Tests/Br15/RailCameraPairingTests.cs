using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

[Trait("Category", "Database")]
public sealed class RailCameraPairingTests(DeviceFixture f) : IClassFixture<DeviceFixture>
{
    private HttpClient Device(string key)
    {
        var client = f.Factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Device-Key", key);
        return client;
    }

    private static MultipartFormDataContent BoxImageMultipart(string deviceCode, string boxCode)
    {
        var meta = new
        {
            messageId = Guid.NewGuid(),
            deviceCode,
            deviceType = "RailCamera",
            rackCode = "R01",
            boxCode,
            tier = 1,
            column = 1,
            capturedAt = DateTimeOffset.UtcNow,
        };
        var form = new MultipartFormDataContent { { new StringContent(JsonSerializer.Serialize(meta, Br15Fixture.Json)), "meta" } };
        var content = new ByteArrayContent(Br15Scenario.Jpeg());
        content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(content, "image", "box.jpg");
        return form;
    }

    [Fact]
    public async Task Unclaimed_rail_camera_pairing_enforces_exact_geometry_locks_rack_and_syncs_heartbeat_layout()
    {
        var farmer1 = await f.CreateFarmerAsync(0);
        var farmer2 = await f.CreateFarmerAsync(0);
        using var admin = f.Admin();
        using var op1 = farmer1.Client(f);
        using var op2 = farmer2.Client(f);

        // 1. Admin registers unclaimed RailCamera with physical 2x3 dimensions.
        var deviceCode = $"RC-PAIR-{f.Next()}";
        var regRes = await Br15Fixture.PostJson(admin, "/api/admin/devices", new
        {
            deviceCode,
            deviceType = "RailCamera",
            hardwareTiers = 2,
            hardwareColumns = 3,
            source = "Real",
        });
        Assert.Equal(HttpStatusCode.Created, regRes.StatusCode);
        var regJson = await Br15Fixture.Body(regRes);
        var deviceJson = regJson.GetProperty("device");
        Assert.Equal("PendingPairing", deviceJson.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, deviceJson.GetProperty("operatorId").ValueKind);
        Assert.Equal(2, deviceJson.GetProperty("hardwareTiers").GetInt32());
        Assert.Equal(3, deviceJson.GetProperty("hardwareColumns").GetInt32());

        var deviceKey = regJson.GetProperty("deviceKey").GetString()!;
        var pairingCode = regJson.GetProperty("pairingCode").GetString()!;
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}$", pairingCode);
        Assert.True(regJson.TryGetProperty("pairingCodeExpiresAt", out _));

        // 2. While PendingPairing: Heartbeat preserves status & has null layout; commands are empty; BoxImage is refused.
        using var pi = Device(deviceKey);
        var hbPending = await Br15Fixture.Body(await Br15Fixture.PostJson(pi, "/api/devices/heartbeat", new { deviceCode, firmwareVersion = "1.0" }));
        Assert.Equal("PendingPairing", hbPending.GetProperty("status").GetString());
        Assert.True(!hbPending.TryGetProperty("layout", out var layoutEl) || layoutEl.ValueKind == JsonValueKind.Null);

        var cmdsPending = await Br15Fixture.Body(await pi.GetAsync($"/api/devices/{deviceCode}/commands"));
        Assert.Empty(cmdsPending.EnumerateArray());

        var imgPending = await pi.PostAsync("/api/devices/ingest/box-images", BoxImageMultipart(deviceCode, "1"));
        Assert.Equal(HttpStatusCode.Forbidden, imgPending.StatusCode);
        Assert.Equal("device.not_paired", await Br15Fixture.ErrorCode(imgPending));

        // 3. Farmer 1 creates a mismatched 2x2 rack (R01) and tries to pair -> rejected with rack_geometry_mismatch, code NOT burned.
        await Br15Fixture.Body(await Br15Fixture.PostJson(op1, "/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 2, columnsPerTier = 2 } },
            autoNumber = new { startFrom = 1, width = 1, scope = "Rack", order = "RowFirst", horizontal = "LeftToRight", vertical = "BottomToTop", prefix = "" },
        }));

        var wrongPair = await Br15Fixture.PostJson(op1, "/api/operators/me/devices/pair", new { rackCode = "R01", pairingCode });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongPair.StatusCode);
        Assert.Equal("device.rack_geometry_mismatch", await Br15Fixture.ErrorCode(wrongPair));

        // Invalid code returns pairing_code_invalid.
        var badCode = await Br15Fixture.PostJson(op1, "/api/operators/me/devices/pair", new { rackCode = "R01", pairingCode = "BAD0-CODE" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, badCode.StatusCode);
        Assert.Equal("device.pairing_code_invalid", await Br15Fixture.ErrorCode(badCode));

        // 4. Farmer 1 resizes R01 to exact 2x3 (6 boxes: T1=[1,2,3], T2=[4,5,6]) and binds with the original pairingCode (ignoring spaces/lowercase).
        var layoutBefore = await Br15Fixture.Body(await op1.GetAsync("/api/boxes/layout"));
        var layoutVersion = layoutBefore.GetProperty("layoutVersion").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(op1, "/api/boxes/wizard", new
        {
            mode = "Replace",
            expectedLayoutVersion = layoutVersion,
            rows = new[] { new { rowCode = "A", rackCount = 1, startRackNo = 1, tiersPerRack = 2, columnsPerTier = 3 } },
            autoNumber = new { startFrom = 1, width = 1, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "BottomToTop", prefix = "" },
        }));

        var pairOk = await Br15Fixture.PostJson(op1, "/api/operators/me/devices/pair", new
        {
            rackCode = "r01",
            pairingCode = pairingCode.ToLowerInvariant().Replace("-", " "),
        });
        Assert.Equal(HttpStatusCode.OK, pairOk.StatusCode);
        var pairedJson = await Br15Fixture.Body(pairOk);
        Assert.Equal("Active", pairedJson.GetProperty("status").GetString());
        Assert.Equal("R01", pairedJson.GetProperty("scope").GetString());
        Assert.Equal(farmer1.OperatorId, pairedJson.GetProperty("operatorId").GetInt64());

        // Single-use code cannot be reused.
        var reuse = await Br15Fixture.PostJson(op2, "/api/operators/me/devices/pair", new { rackCode = "R01", pairingCode });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, reuse.StatusCode);
        Assert.Equal("device.pairing_code_invalid", await Br15Fixture.ErrorCode(reuse));

        // 5. Heartbeat now returns layout with exact boxMap.
        var hbBound = await Br15Fixture.Body(await Br15Fixture.PostJson(pi, "/api/devices/heartbeat", new { deviceCode, firmwareVersion = "1.1" }));
        Assert.Equal("Active", hbBound.GetProperty("status").GetString());
        var layout = hbBound.GetProperty("layout");
        Assert.Equal("R01", layout.GetProperty("rackCode").GetString());
        Assert.Equal(2, layout.GetProperty("tiers").GetInt32());
        Assert.Equal(3, layout.GetProperty("columns").GetInt32());
        Assert.Equal(["1", "2", "3"], layout.GetProperty("boxMap")[0].EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(["4", "5", "6"], layout.GetProperty("boxMap")[1].EnumerateArray().Select(e => e.GetString()!).ToArray());

        // 6. Bound rack structure is locked, while renaming box codes on the same grid is allowed and reflected in heartbeat.
        var curLayout = await Br15Fixture.Body(await op1.GetAsync("/api/boxes/layout"));
        var curVer = curLayout.GetProperty("layoutVersion").GetString()!;
        var firstSlotId = curLayout.GetProperty("items").EnumerateArray().First(i => i.GetProperty("slotCode").GetString() == "1").GetProperty("slotId").GetInt64();

        var resizeBlocked = await Br15Fixture.PostJson(op1, "/api/boxes/racks/resize", new
        {
            rowCode = "A", rackNo = 1, tiersPerRack = 2, columnsPerTier = 4, expectedLayoutVersion = curVer,
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, resizeBlocked.StatusCode);
        Assert.Equal("box.rack_locked_by_rail_camera", await Br15Fixture.ErrorCode(resizeBlocked));

        var removeBlocked = await Br15Fixture.PostJson(op1, "/api/boxes/remove", new { slotIds = new[] { firstSlotId }, expectedLayoutVersion = curVer });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, removeBlocked.StatusCode);
        Assert.Equal("box.rack_locked_by_rail_camera", await Br15Fixture.ErrorCode(removeBlocked));

        var createBlocked = await Br15Fixture.PostJson(op1, "/api/boxes", new { slotCode = "99", rowCode = "A", rackNo = 1, tierNo = 3, columnNo = 1 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, createBlocked.StatusCode);
        Assert.Equal("box.rack_locked_by_rail_camera", await Br15Fixture.ErrorCode(createBlocked));

        var unnumberBlocked = await op1.PatchAsJsonAsync("/api/boxes/bulk", new
        {
            expectedLayoutVersion = curVer,
            updates = new[] { new { slotId = firstSlotId, updateSlotCode = true, slotCode = (string?)null } },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unnumberBlocked.StatusCode);
        Assert.Equal("box.rack_locked_by_rail_camera", await Br15Fixture.ErrorCode(unnumberBlocked));

        // Renaming box "1" -> "A1" works and updates heartbeat layout.boxMap!
        var renameRes = await op1.PatchAsJsonAsync("/api/boxes/bulk", new
        {
            expectedLayoutVersion = curVer,
            updates = new[] { new { slotId = firstSlotId, updateSlotCode = true, slotCode = "A1" } },
        });
        Assert.Equal(HttpStatusCode.OK, renameRes.StatusCode);

        var hbAfterRename = await Br15Fixture.Body(await Br15Fixture.PostJson(pi, "/api/devices/heartbeat", new { deviceCode }));
        Assert.Equal("A1", hbAfterRename.GetProperty("layout").GetProperty("boxMap")[0][0].GetString());

        // 7. Operator cannot unpair or move camera.
        var opUnpair = await op1.PostAsJsonAsync($"/api/admin/devices/{deviceCode}/unpair", new { });
        Assert.Equal(HttpStatusCode.Forbidden, opUnpair.StatusCode);

        // 8. Admin unpairs camera -> PendingPairing again with a new pairing code.
        var unpairRes = await Br15Fixture.PostJson(admin, $"/api/admin/devices/{deviceCode}/unpair", new { });
        Assert.Equal(HttpStatusCode.OK, unpairRes.StatusCode);
        var unpairJson = await Br15Fixture.Body(unpairRes);
        Assert.Equal("PendingPairing", unpairJson.GetProperty("device").GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, unpairJson.GetProperty("device").GetProperty("operatorId").ValueKind);
        var codeAfterUnpair = unpairJson.GetProperty("pairingCode").GetString()!;

        // Admin reissues pairing code -> codeAfterUnpair is invalidated and newCode works for Farmer 2.
        var reissueRes = await admin.PostAsync($"/api/admin/devices/{deviceCode}/reissue-pairing-code", null);
        Assert.Equal(HttpStatusCode.OK, reissueRes.StatusCode);
        var newCode = (await Br15Fixture.Body(reissueRes)).GetProperty("pairingCode").GetString()!;
        Assert.NotEqual(codeAfterUnpair, newCode);

        await Br15Fixture.Body(await Br15Fixture.PostJson(op2, "/api/boxes/wizard", new
        {
            mode = "Create",
            rows = new[] { new { rowCode = "B", rackCount = 1, startRackNo = 2, tiersPerRack = 2, columnsPerTier = 3 } },
            autoNumber = new { startFrom = 10, width = 2, scope = "Farm", order = "RowFirst", horizontal = "LeftToRight", vertical = "BottomToTop", prefix = "" },
        }));

        var oldCodeRejected = await Br15Fixture.PostJson(op2, "/api/operators/me/devices/pair", new { rackCode = "R02", pairingCode = codeAfterUnpair });
        Assert.Equal("device.pairing_code_invalid", await Br15Fixture.ErrorCode(oldCodeRejected));

        var op2Pair = await Br15Fixture.PostJson(op2, "/api/operators/me/devices/pair", new { rackCode = "R02", pairingCode = newCode });
        Assert.Equal(HttpStatusCode.OK, op2Pair.StatusCode);
        Assert.Equal("R02", (await Br15Fixture.Body(op2Pair)).GetProperty("scope").GetString());

        await using var db = f.OpenDb();
        Assert.True(await db.AuditLogs.AnyAsync(a => a.ActionType == "pair_rail_camera"));
        Assert.True(await db.AuditLogs.AnyAsync(a => a.ActionType == "unpair_rail_camera"));
    }
}
