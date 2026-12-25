using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Grading;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Devices;

public sealed class StationMeasurementForm
{
    /// <summary>Phần meta JSON của bản tin trạm đo.</summary>
    [FromForm(Name = "meta")] public string Meta { get; set; } = "";
    [FromForm(Name = "white")] public IFormFile? White { get; set; }
    [FromForm(Name = "red")] public IFormFile? Red { get; set; }
}

public sealed class BoxImageForm
{
    [FromForm(Name = "meta")] public string Meta { get; set; } = "";
    [FromForm(Name = "image")] public IFormFile? Image { get; set; }
}

/// <summary>
/// API nhận dữ liệu cho thiết bị thật và tool giả lập (mục 11 của Hướng dẫn, BR-230). Xác thực bằng header X-Device-Key;
/// chống lặp bằng Idempotency-Key = mã bản tin. 202 đã nhận; 409 trùng; 404 không có lượt đo mở; 403 thiết bị chưa đăng ký, đã gỡ
/// hoặc ngoài phạm vi; 422 thiếu trường hoặc vi phạm quy tắc đo.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/devices")]
public sealed class DevicesController(DeviceIngestService ingest) : ControllerBase
{
    private const long MaxRequestBytes = 40 * 1024 * 1024;

    [EndpointSummary("Ghi nhận tín hiệu kết nối từ thiết bị")]
    [HttpPost("heartbeat")]
    public async Task<ActionResult<HeartbeatResponse>> Heartbeat(HeartbeatMessage msg, [FromHeader(Name = "X-Device-Key")] string? key, CancellationToken ct)
        => Ok(await ingest.HeartbeatAsync(msg, key, ct));

    [EndpointSummary("Tra cứu phiên đo đang mở của thiết bị")]
    [HttpGet("{code}/open-session")]
    public async Task<ActionResult<OpenSessionResponse>> OpenSession(string code, [FromHeader(Name = "X-Device-Key")] string? key, CancellationToken ct)
        => Ok(await ingest.OpenSessionAsync(code, key, ct));

    [EndpointSummary("Gửi kết quả đo từ trạm")]
    [HttpPost("ingest/measurements"), Consumes("multipart/form-data"), RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<IngestAccepted>> Measurement([FromForm] StationMeasurementForm form, [FromHeader(Name = "X-Device-Key")] string? key,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => Accepted(await ingest.MeasurementAsync(form.Meta, form.White, form.Red, key, idempotencyKey, ct));

    [EndpointSummary("Gửi ảnh hộp nuôi từ thiết bị")]
    [HttpPost("ingest/box-images"), Consumes("multipart/form-data"), RequestSizeLimit(MaxRequestBytes)]
    public async Task<ActionResult<IngestAccepted>> BoxImage([FromForm] BoxImageForm form, [FromHeader(Name = "X-Device-Key")] string? key,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => Accepted(await ingest.BoxImageAsync(form.Meta, form.Image, key, idempotencyKey, ct));

    [EndpointSummary("Gửi số đo chất lượng nước")]
    [HttpPost("ingest/water-readings")]
    public async Task<ActionResult<IngestAccepted>> Water(WaterReadingMessage msg, [FromHeader(Name = "X-Device-Key")] string? key,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => Accepted(await ingest.WaterReadingAsync(msg, key, idempotencyKey, ct));

    [EndpointSummary("Gửi kết quả hiệu chuẩn thiết bị")]
    [HttpPost("calibration")]
    public async Task<ActionResult<IngestAccepted>> Calibration(CalibrationMessage msg, [FromHeader(Name = "X-Device-Key")] string? key,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey, CancellationToken ct)
        => Accepted(await ingest.CalibrationAsync(msg, key, idempotencyKey, ct));

    [EndpointSummary("Lấy danh sách lệnh dành cho thiết bị")]
    [HttpGet("{code}/commands")]
    public async Task<ActionResult<IReadOnlyList<DeviceCommandResponse>>> Commands(string code, [FromHeader(Name = "X-Device-Key")] string? key, CancellationToken ct)
        => Ok(await ingest.CommandsAsync(code, key, ct));

    [EndpointSummary("Xác nhận lệnh thiết bị")]
    [HttpPost("commands/{id:long}/ack")]
    public async Task<IActionResult> Ack(long id, [FromHeader(Name = "X-Device-Key")] string? key, [FromQuery] string? deviceCode, CancellationToken ct)
    {
        await ingest.AckCommandAsync(id, deviceCode, key, ct);
        return NoContent();
    }
}

[ApiController]
[Authorize]
public sealed class DeviceManagementController(DeviceAdminService devices, DeviceDataService data) : ControllerBase
{
    [HttpPost("api/admin/devices"), Authorize(Policy = Policies.Admin)]
    [EndpointSummary("Admin đăng ký thiết bị với mã, loại, phạm vi; khoá thiết bị chỉ trả về một lần (BR-116, BR-230)")]
    public async Task<ActionResult<DeviceRegisteredResponse>> Register(RegisterDeviceRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await devices.RegisterAsync(req, ct));

    [EndpointSummary("Thiết bị đã đăng ký theo trang, lọc theo trại, loại, trạng thái; q tìm theo mã thiết bị, tên trại")]
    [HttpGet("api/admin/devices"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<DevicePage>> List([FromQuery] DeviceListQuery filter, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await devices.PageAsync(filter, paging, ct));

    [EndpointSummary("Đổi khóa xác thực của thiết bị")]
    [HttpPost("api/admin/devices/{code}/rotate-key"), Authorize(Policy = Policies.Admin)]
    public async Task<IActionResult> RotateKey(string code, CancellationToken ct) => Ok(new { deviceKey = await devices.RotateKeyAsync(code, ct) });

    [EndpointSummary("Gỡ thiết bị")]
    [HttpPost("api/admin/devices/{code}/remove"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<DeviceResponse>> Remove(string code, CancellationToken ct) => Ok(await devices.RemoveAsync(code, ct));

    [EndpointSummary("Cấp lại mã ghép nối mới cho camera chạy dàn đang chờ gắn")]
    [HttpPost("api/admin/devices/{code}/reissue-pairing-code"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<PairingCodeIssuedResponse>> ReissuePairingCode(string code, CancellationToken ct)
        => Ok(await devices.ReissuePairingCodeAsync(code, ct));

    [EndpointSummary("Admin gỡ camera chạy dàn khỏi dàn hiện tại và cấp mã ghép nối mới")]
    [HttpPost("api/admin/devices/{code}/unpair"), Authorize(Policy = Policies.Admin)]
    public async Task<ActionResult<PairingCodeIssuedResponse>> Unpair(string code, [FromBody] UnpairRailCameraRequest? req, CancellationToken ct)
        => Ok(await devices.UnpairAsync(code, req, ct));

    [EndpointSummary("Liệt kê thiết bị của hộ nuôi")]
    [HttpGet("api/operators/me/devices"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<IReadOnlyList<DeviceResponse>>> Mine(CancellationToken ct) => Ok(await devices.ListMineAsync(ct));

    [EndpointSummary("Hộ nuôi nhập mã ghép nối để gắn camera chạy dàn vào một dàn đúng số tầng × số cột")]
    [HttpPost("api/operators/me/devices/pair"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<DeviceResponse>> PairRailCamera(PairRailCameraRequest req, CancellationToken ct)
        => Ok(await devices.PairRailCameraAsync(req, ct));

    [HttpPost("api/devices/{code}/calibrations")]
    [EndpointSummary("Ghi hiệu chuẩn tay (quả cân chuẩn, dung dịch chuẩn) vào nhật ký kiểm toán (BR-225)")]
    public async Task<ActionResult<DeviceResponse>> Calibrate(string code, ManualCalibrationRequest req, CancellationToken ct)
        => Ok(await devices.RecordCalibrationAsync(code, req, ct));

    [HttpPost("api/devices/{code}/commands")]
    [EndpointSummary("Lệnh cho camera chạy dàn: quét dàn, quét một hộp khi có cảnh báo, về chỗ đỗ")]
    public async Task<ActionResult<DeviceCommandResponse>> Command(string code, DeviceCommandRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await devices.CommandAsync(code, req, ct));

    [HttpPut("api/devices/{code}/schedule")]
    [EndpointSummary("Cập nhật lịch quét cả dàn tự động hằng ngày cho camera chạy dàn")]
    public async Task<ActionResult<DeviceResponse>> UpdateSchedule(string code, UpdateDeviceScheduleRequest req, CancellationToken ct)
        => Ok(await devices.UpdateScheduleAsync(code, req, ct));

    [HttpGet("api/batches/{code}/water-readings")]
    [EndpointSummary("Chỉ số nước của đợt lưu nuôi, chỉ để vẽ biểu đồ (BR-115)")]
    public async Task<ActionResult<IReadOnlyList<WaterReadingResponse>>> Water(string code, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken ct)
        => Ok(await data.WaterAsync(code, from, to, ct));

    [EndpointSummary("Liệt kê ảnh thiết bị theo lô")]
    [HttpGet("api/batches/{code}/device-images")]
    public async Task<ActionResult<IReadOnlyList<DeviceImageResponse>>> Images(string code, [FromQuery] string? slotCode, CancellationToken ct)
        => Ok(await data.BoxImagesAsync(code, slotCode, ct));

    [EndpointSummary("Phân trang ảnh thiết bị theo lô")]
    [HttpGet("api/batches/{code}/device-images/paged")]
    public async Task<ActionResult<PagedResult<DeviceImageResponse>>> ImagesPaged(
        string code, [FromQuery] string? slotCode, [FromQuery] PageQuery paging, CancellationToken ct)
        => Ok(await data.BoxImagesPagedAsync(code, slotCode, paging, ct));

    [EndpointSummary("Liệt kê ảnh gần nhất của hộp do thiết bị của hộ nuôi chụp")]
    [HttpGet("api/operators/me/slots/{slotCode}/device-images"), Authorize(Policy = Policies.Operator)]
    public async Task<ActionResult<IReadOnlyList<DeviceImageResponse>>> SlotImages(string slotCode, [FromQuery] DateTimeOffset? since, CancellationToken ct)
        => Ok(await data.OperatorSlotImagesAsync(slotCode, since, ct));

    [EndpointSummary("Tải tệp ảnh do thiết bị gửi")]
    [HttpGet("api/device-images/{id:long}/file")]
    public async Task<IActionResult> ImageFile(long id, CancellationToken ct)
    {
        var (content, type) = await data.BoxImageFileAsync(id, ct);
        return File(content, type);
    }
}

[ApiController]
[Authorize]
public sealed class MeasurementSessionsController(MeasurementSessionService sessions) : ControllerBase
{
    [HttpGet("api/batches/{code}/measurement-sessions")]
    public async Task<ActionResult<PagedResult<SessionResponse>>> History(string code, [FromQuery] PageQuery paging,
        [FromQuery] string? search, [FromQuery] string? status, [FromQuery] string? stationCode, CancellationToken ct)
        => Ok(await sessions.HistoryAsync(code, paging, search, status, stationCode, ct));

    [HttpPost("api/batches/{code}/gradeai-labels")]
    [EndpointSummary("Gắn số cua theo lô cho trạm GradeAI")]
    public async Task<ActionResult<GradeAiLabelsResponse>> GradeAiLabels(string code, GradeAiLabelsRequest req, CancellationToken ct)
        => Ok(await sessions.AssignLabelsAsync(code, req, ct));

    [HttpPost("api/batches/{code}/start-harvest")]
    [EndpointSummary("Bắt đầu thu hoạch: Lô chuyển Harvesting, từng con được đưa qua trạm đo (BR-150)")]
    public async Task<IActionResult> StartHarvest(string code, [FromBody] CrabShare.Api.Features.Holding.StartHarvestRequest? req, CancellationToken ct)
        => Ok(new { status = await sessions.StartHarvestAsync(code, ct, req) });

    [HttpPost("api/measurement-sessions")]
    [EndpointSummary("Mở lượt đo với mã cua trước khi đặt cua vào trạm (BR-224)")]
    public async Task<ActionResult<SessionResponse>> Open(OpenSessionRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sessions.OpenAsync(req, ct));

    [HttpPost("api/measurement-sessions/{sessionNo}/remeasure")]
    [EndpointSummary("Mở lượt cân lại cùng mã cua, giữ nguyên kết quả và ảnh của lượt cũ")]
    public async Task<ActionResult<SessionResponse>> Remeasure(string sessionNo, RemeasureSessionRequest req, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, await sessions.RemeasureAsync(sessionNo, req, ct));

    [EndpointSummary("Xem phiên đo theo mã")]
    [HttpGet("api/measurement-sessions/{sessionNo}")]
    public async Task<ActionResult<SessionResponse>> Get(string sessionNo, CancellationToken ct) => Ok(await sessions.GetAsync(sessionNo, ct));

    [EndpointSummary("Hủy phiên đo")]
    [HttpPost("api/measurement-sessions/{sessionNo}/cancel")]
    public async Task<ActionResult<SessionResponse>> Cancel(string sessionNo, CancellationToken ct) => Ok(await sessions.CancelAsync(sessionNo, ct));
}
