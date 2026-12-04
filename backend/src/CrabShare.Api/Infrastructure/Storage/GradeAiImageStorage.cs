using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Security.Cryptography;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Storage;

[Table("gradeai_image_blob")]
internal sealed class GradeAiImageBlob
{
    [Key, Column("image_uri"), MaxLength(450)]
    public required string Uri { get; init; }

    [Column("image_bytes", TypeName = "varbinary(max)")]
    public required byte[] Bytes { get; init; }
}

public sealed class GradeAiImageStorage(AppDbContext db, IFileStorage legacy)
{
    // Đăng ký ảnh trong cùng giao dịch với phiên đo và bản tin thiết bị.
    public StoredFile AddJpeg(byte[] bytes, string folder)
    {
        var uri = $"{folder}/{Guid.NewGuid():N}.jpg";
        db.Set<GradeAiImageBlob>().Add(new GradeAiImageBlob { Uri = uri, Bytes = bytes });
        return new StoredFile(uri, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes.Length, "image/jpeg");
    }

    public async Task<Stream> OpenReadAsync(string uri, CancellationToken ct)
    {
        var bytes = await ReadStoredBytesAsync(uri, ct);
        return bytes is null ? await legacy.OpenReadAsync(uri, ct) : new MemoryStream(bytes, writable: false);
    }

    public async Task<byte[]> ReadAllAsync(string uri, CancellationToken ct)
    {
        var bytes = await ReadStoredBytesAsync(uri, ct);
        if (bytes is not null) return bytes;
        await using var original = await legacy.OpenReadAsync(uri, ct);
        using var buffer = new MemoryStream();
        await original.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }

    private Task<byte[]?> ReadStoredBytesAsync(string uri, CancellationToken ct) =>
        db.Set<GradeAiImageBlob>().AsNoTracking().Where(image => image.Uri == uri)
            .Select(image => (byte[]?)image.Bytes).SingleOrDefaultAsync(ct);
}
