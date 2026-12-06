using System.Net;
using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Holding;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

[Trait("Category", "Database")]
public class PrivateGradingBatchTests(Br15Fixture fixture) : IClassFixture<Br15Fixture>
{
    [Fact]
    public async Task Owner_can_prepare_one_private_batch_with_unmeasured_labels()
    {
        var farm = await fixture.CreateFarmerAsync();
        using var owner = farm.Client(fixture);
        const string create = "/api/operators/me/grading-test-batch";
        var response = await owner.PostAsync(create, null);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var batch = (await response.Content.ReadFromJsonAsync<BatchResponse>())!;
        Assert.Equal("GradingTest", batch.Status);
        Assert.False(batch.HasHolding);
        Assert.Empty(batch.Offers);
        var again = await owner.PostAsync(create, null);
        Assert.Equal(batch.BatchCode, (await again.Content.ReadFromJsonAsync<BatchResponse>())!.BatchCode);
        var units = (await owner.GetFromJsonAsync<List<CrabUnitResponse>>($"/api/batches/{batch.BatchCode}/crab-units"))!;
        Assert.Equal(6, units.Count);
        Assert.All(units, c => Assert.Null(c.ReceivedWeightG));
        Assert.Equal(6, units.Select(c => c.GradeAiTag).Distinct().Count());

        using var guest = fixture.Factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await guest.GetAsync($"/api/batches/{batch.BatchCode}")).StatusCode);
        Assert.DoesNotContain(batch.BatchCode, await guest.GetStringAsync("/api/batches"));
        using var other = (await fixture.CreateFarmerAsync()).Client(fixture);
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync($"/api/batches/{batch.BatchCode}/crab-units")).StatusCode);
        using var customer = fixture.Client(await fixture.CreateUserAsync("Buyer", Roles.Customer), Roles.Customer);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.PostAsync(create, null)).StatusCode);
        await using var db = fixture.OpenDb();
        Assert.False(await db.MeasurementSessions.AnyAsync());
    }
}
