using Dapper;
using Microsoft.AspNetCore.Mvc;
using VetClinic.Web.Data;
using VetClinic.Web.Middleware;
using VetClinic.Web.Models;
using VetClinic.Web.Services;

namespace VetClinic.Web.Controllers;

[ApiController]
[Route("api/doctor")]
public sealed class DoctorController : ControllerBase
{
    private readonly DoctorService _doctor;
    private readonly PostgresConnectionFactory _pg;

    public DoctorController(DoctorService doctor, PostgresConnectionFactory pg)
    {
        _doctor = doctor;
        _pg = pg;
    }

    [HttpGet("queue")]
    public async Task<ActionResult<List<CitaAgendaDto>>> GetQueue(
        [FromQuery] bool incluirFinalizadas = true,
        CancellationToken ct = default)
    {
        var session = HttpContext.RequireRole("Doctor");
        var vetId = session.VeterinarioId
            ?? throw new UnauthorizedAccessException("Su usuario de Doctor no tiene un veterinario asignado.");

        var queue = await _doctor.GetDoctorQueueAsync(vetId, incluirFinalizadas, ct);
        return Ok(queue);
    }

    [HttpGet("catalogs")]
    public async Task<ActionResult> GetCatalogs(CancellationToken ct)
    {
        HttpContext.RequireRole("Doctor");
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var medicamentos = (await conn.QueryAsync<MedicamentoDto>(
            "SELECT id, nombre, presentacion, stock FROM medicamentos ORDER BY nombre;")).ToList();
        var servicios = (await conn.QueryAsync<ServicioDto>(
            "SELECT id, nombre, precio_base FROM servicios ORDER BY nombre;")).ToList();

        return Ok(new { medicamentos, servicios });
    }

    [HttpGet("citas/{id:int}")]
    public async Task<ActionResult<DoctorCitaDetalleDto>> GetCitaDetalle(int id, CancellationToken ct)
    {
        var session = HttpContext.RequireRole("Doctor");
        var vetId = session.VeterinarioId
            ?? throw new UnauthorizedAccessException("Su usuario de Doctor no tiene un veterinario asignado.");

        var detalle = await _doctor.GetCitaDetalleAsync(id, vetId, ct);
        return Ok(detalle);
    }

    [HttpPost("citas/{id:int}/finalizar")]
    public async Task<ActionResult> FinalizarCita(int id, [FromBody] FinalizarCitaRequest req, CancellationToken ct)
    {
        var session = HttpContext.RequireRole("Doctor");
        var vetId = session.VeterinarioId
            ?? throw new UnauthorizedAccessException("Su usuario de Doctor no tiene un veterinario asignado.");

        await _doctor.FinalizarCitaAsync(id, vetId, req, session, ct);
        return Ok(new { message = "Consulta guardada y marcada como Finalizada." });
    }
}
