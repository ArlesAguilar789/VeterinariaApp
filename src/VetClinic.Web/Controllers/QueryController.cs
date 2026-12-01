using Microsoft.AspNetCore.Mvc;
using VetClinic.Web.Middleware;
using VetClinic.Web.Models;
using VetClinic.Web.Services;

namespace VetClinic.Web.Controllers;

[ApiController]
[Route("api/queries")]
public sealed class QueryController : ControllerBase
{
    private readonly QueryService _queries;

    public QueryController(QueryService queries)
    {
        _queries = queries;
    }

    [HttpGet("meta")]
    public async Task<ActionResult<QueryMetadataDto>> GetMetadata(CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin", "Recepcionista", "Doctor");
        return Ok(await _queries.GetMetadataAsync(actor, ct));
    }

    [HttpPost("run")]
    public async Task<ActionResult<VisualQueryResultDto>> Run([FromBody] VisualQueryRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin", "Recepcionista", "Doctor");
        return Ok(await _queries.RunAsync(req, actor, ct));
    }

    [HttpPost("csv")]
    public async Task<IActionResult> ExportCsv([FromBody] VisualQueryRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin", "Recepcionista", "Doctor");
        var bytes = await _queries.ExportCsvAsync(req, actor, ct);
        var dataset = string.IsNullOrWhiteSpace(req.Dataset) ? "consulta" : req.Dataset.Trim().ToLowerInvariant();
        return File(bytes, "text/csv; charset=utf-8", $"consulta-{dataset}-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv");
    }
}
