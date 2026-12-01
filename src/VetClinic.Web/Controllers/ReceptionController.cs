using Microsoft.AspNetCore.Mvc;
using VetClinic.Web.Middleware;
using VetClinic.Web.Models;
using VetClinic.Web.Services;

namespace VetClinic.Web.Controllers;

[ApiController]
[Route("api/reception")]
public sealed class ReceptionController : ControllerBase
{
    private readonly ReceptionService _reception;

    public ReceptionController(ReceptionService reception)
    {
        _reception = reception;
    }

    [HttpGet("catalogs")]
    public async Task<ActionResult> GetCatalogs(CancellationToken ct)
    {
        HttpContext.RequireRole("Recepcionista");
        var data = await _reception.GetCatalogsAsync(ct);
        return Ok(data);
    }

    [HttpGet("agenda")]
    public async Task<ActionResult<List<CitaAgendaDto>>> GetAgenda(
        [FromQuery] DateTime? fecha,
        [FromQuery] int? veterinarioId,
        [FromQuery] bool todas = false,
        CancellationToken ct = default)
    {
        HttpContext.RequireRole("Recepcionista");
        var items = await _reception.GetAgendaAsync(fecha, veterinarioId, todas, ct);
        return Ok(items);
    }

    [HttpPost("duenos")]
    public async Task<ActionResult<DuenoDto>> CreateDueno([FromBody] CreateDuenoRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Recepcionista");
        var created = await _reception.CreateDuenoAsync(req, actor, ct);
        return Ok(created);
    }

    [HttpPost("mascotas")]
    public async Task<ActionResult<MascotaDto>> CreateMascota([FromBody] CreateMascotaRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Recepcionista");
        var created = await _reception.CreateMascotaAsync(req, actor, ct);
        return Ok(created);
    }

    [HttpPost("citas")]
    public async Task<ActionResult<CitaAgendaDto>> CreateCita([FromBody] CreateCitaRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Recepcionista");
        var created = await _reception.CreateCitaAsync(req, actor, ct);
        return Ok(created);
    }

    [HttpPatch("citas/{id:int}/estado")]
    public async Task<ActionResult> UpdateCitaEstado(int id, [FromBody] UpdateCitaStatusRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Recepcionista");
        await _reception.UpdateCitaEstadoAsync(id, req.Estado, actor, ct);
        return Ok(new { message = "Estado de cita actualizado." });
    }

    [HttpGet("pagos")]
    public async Task<ActionResult<List<PagoDto>>> GetPagos(CancellationToken ct)
    {
        HttpContext.RequireRole("Recepcionista");
        return Ok(await _reception.GetPagosRecientesAsync(ct));
    }

    [HttpPost("pagos")]
    public async Task<ActionResult<PagoDto>> RegistrarPago([FromBody] PagoRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Recepcionista");
        var pago = await _reception.RegistrarPagoAsync(req, actor, ct);
        return Ok(pago);
    }
}
