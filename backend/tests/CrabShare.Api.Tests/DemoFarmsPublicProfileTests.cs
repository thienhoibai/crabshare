using CrabShare.Api.Infrastructure.Persistence;

namespace CrabShare.Api.Tests;

/// <summary>Khai báo công khai của 10 trại mẫu: có tên chủ trại và ảnh minh hoạ, tệp ảnh có thật trong web/public.</summary>
public class DemoFarmsPublicProfileTests
{
    private static readonly string[] PhotoFiles =
        ["nam-can", "dat-mui", "dam-doi", "cai-doi-vam", "ganh-hao", "cai-nuoc", "quang-yen", "tien-yen", "tien-lang", "kim-son"];

    [Fact]
    public void Every_demo_farm_publishes_its_owner_name_and_an_illustrative_photo()
    {
        var settings = DemoFarmsSeeder.PublicProfileSettings().ToDictionary(s => s.Key, s => s.Value);

        Assert.Equal(PhotoFiles.Length, DemoFarmsSeeder.Farms.Count + 1);
        Assert.Equal(PhotoFiles.Length * 10, settings.Count);
        Assert.Equal(DemoFarmsSeeder.SampleFarmOwnerName, settings["PublicFarmProfiles:Profiles:0:OwnerName"]);
        for (var i = 0; i < PhotoFiles.Length; i++)
        {
            var prefix = $"PublicFarmProfiles:Profiles:{i}:";
            Assert.Equal($"/landing/chu-trai/{PhotoFiles[i]}.jpg", settings[prefix + "OwnerPhotoUrl"]);
            Assert.False(string.IsNullOrWhiteSpace(settings[prefix + "OwnerName"]));
            if (i > 0) Assert.Equal(DemoFarmsSeeder.Farms[i - 1].OwnerName, settings[prefix + "OwnerName"]);
        }
    }

    [Fact]
    public void Every_illustrative_photo_exists_in_the_web_public_folder()
    {
        // Thư mục gốc của repo: đi ngược từ thư mục chạy test tới nơi có web/public.
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(Path.Combine(root.FullName, "web", "public"))) root = root.Parent;
        Assert.NotNull(root);

        foreach (var setting in DemoFarmsSeeder.PublicProfileSettings().Where(s => s.Key.EndsWith(":OwnerPhotoUrl", StringComparison.Ordinal)))
        {
            var file = Path.Combine(root!.FullName, "web", "public", setting.Value.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file), $"Thiếu ảnh {setting.Value}");
        }
    }
}
