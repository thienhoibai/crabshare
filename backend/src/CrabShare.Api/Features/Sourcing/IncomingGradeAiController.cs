using CrabShare.Api.Common.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CrabShare.Api.Features.Sourcing;

[ApiController]
[Authorize(Policy = Policies.Qc)]
[Route("api/goods-receipts/{receiptNo}/gradeai")]
public sealed class IncomingGradeAiController(IncomingGradeAiService gradeAi) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IncomingAssessmentsResponse>> Read(string receiptNo, CancellationToken ct)
        => Ok(await gradeAi.ReadAsync(receiptNo, ct));

    [HttpPost]
    public async Task<ActionResult<IncomingAssessmentResponse>> Open(string receiptNo, CancellationToken ct)
        => Ok(await gradeAi.OpenAsync(receiptNo, ct));

    [HttpDelete("{sessionNo}")]
    public async Task<IActionResult> Cancel(string receiptNo, string sessionNo, CancellationToken ct)
    {
        await gradeAi.CancelAsync(receiptNo, sessionNo, ct);
        return NoContent();
    }

    [HttpPost("{sessionNo}/process")]
    public async Task<IActionResult> Reprocess(string receiptNo, string sessionNo, CancellationToken ct)
    {
        await gradeAi.ReprocessAsync(receiptNo, sessionNo, ct);
        return NoContent();
    }

    [HttpGet("{sessionNo}/images/{kind}")]
    public async Task<IActionResult> Image(string receiptNo, string sessionNo, string kind, CancellationToken ct)
        => File(await gradeAi.OpenImageAsync(receiptNo, sessionNo, kind, ct), "image/jpeg");
}
