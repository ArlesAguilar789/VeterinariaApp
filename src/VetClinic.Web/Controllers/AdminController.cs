using Dapper;
using Microsoft.AspNetCore.Mvc;
using VetClinic.Web.Data;
using VetClinic.Web.Middleware;
using VetClinic.Web.Models;
using VetClinic.Web.Services;

namespace VetClinic.Web.Controllers;

[ApiController]
[Route("api/admin")]
public sealed class AdminController : ControllerBase
{
    private readonly MonitorService _monitor;
    private readonly AuthService _auth;
    private readonly AuditService _audit;
    private readonly MigrationService _migration;
    private readonly BackupService _backup;
    private readonly CatalogService _catalog;
    private readonly PostgresConnectionFactory _pg;

    public AdminController(
        MonitorService monitor,
        AuthService auth,
        AuditService audit,
        MigrationService migration,
        BackupService backup,
        CatalogService catalog,
        PostgresConnectionFactory pg)
    {
        _monitor = monitor;
        _auth = auth;
        _audit = audit;
        _migration = migration;
        _backup = backup;
        _catalog = catalog;
        _pg = pg;
    }

    [HttpGet("monitor")]
    public async Task<ActionResult<MonitorDashboardDto>> GetMonitor(CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        return Ok(await _monitor.GetDashboardAsync(ct));
    }

    [HttpGet("veterinarios")]
    public async Task<ActionResult<List<VeterinarioDto>>> GetVeterinarios(CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        if (_pg.IsRecentlyDown)
        {
            return Ok(new List<VeterinarioDto>());
        }

        try
        {
            await using var conn = await _pg.OpenFastConnectionAsync(ct);
            var vets = await conn.QueryAsync<VeterinarioDto>(
                "SELECT id, nombre, apellido, cedula FROM veterinarios ORDER BY nombre, apellido;");
            _pg.MarkHealthy();
            return Ok(vets.ToList());
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException)
        {
            _pg.MarkDown();
            return Ok(new List<VeterinarioDto>());
        }
    }

    [HttpGet("staff")]
    public async Task<ActionResult<List<StaffUserDto>>> GetStaff(CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        return Ok(await _auth.GetStaffAsync(ct));
    }

    [HttpPost("staff")]
    public async Task<ActionResult<StaffUserDto>> CreateStaff([FromBody] CreateUserRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _auth.CreateStaffAsync(req, actor, ct));
    }

    [HttpPut("staff/{id:int}")]
    public async Task<ActionResult<StaffUserDto>> UpdateStaff(int id, [FromBody] UpdateUserRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _auth.UpdateStaffAsync(id, req, actor, ct));
    }

    [HttpPost("staff/{id:int}/deactivate")]
    public async Task<ActionResult> DeactivateStaff(int id, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        await _auth.DeactivateStaffAsync(id, actor, ct);
        return Ok(new { message = "Usuario desactivado correctamente." });
    }

    [HttpGet("sessions")]
    public async Task<ActionResult<List<ActiveSessionDto>>> GetActiveSessions(CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        return Ok(await _auth.GetActiveSessionsAsync(ct));
    }

    [HttpPost("sessions/{id:guid}/force-logout")]
    public async Task<ActionResult> ForceLogout(Guid id, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        await _auth.ForceLogoutAsync(id, actor, ct);
        return Ok(new { message = "Cierre de sesión forzado ejecutado." });
    }

    [HttpGet("audit")]
    public async Task<ActionResult<List<AuditoriaRecordDto>>> GetAudit(
        [FromQuery] DateTime? fechaDesde,
        [FromQuery] DateTime? fechaHasta,
        [FromQuery] int? usuarioId,
        [FromQuery] string? baseDatos,
        CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        var filter = new AuditoriaFilter
        {
            FechaDesde = fechaDesde,
            FechaHasta = fechaHasta,
            UsuarioId = usuarioId,
            BaseDatos = baseDatos
        };
        return Ok(await _audit.QueryAsync(filter, ct));
    }

    [HttpGet("audit/csv")]
    public async Task<IActionResult> ExportAuditCsv(
        [FromQuery] DateTime? fechaDesde,
        [FromQuery] DateTime? fechaHasta,
        [FromQuery] int? usuarioId,
        [FromQuery] string? baseDatos,
        CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        var filter = new AuditoriaFilter
        {
            FechaDesde = fechaDesde,
            FechaHasta = fechaHasta,
            UsuarioId = usuarioId,
            BaseDatos = baseDatos
        };
        var csv = await _audit.ExportCsvAsync(filter, ct);
        return File(csv, "text/csv; charset=utf-8", $"auditoria-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv");
    }

    [HttpGet("migrations/pending")]
    public async Task<ActionResult<List<PendingMigrationDto>>> GetPendingMigrations(CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        return Ok(await _migration.GetPendingAsync(ct));
    }

    [HttpPost("migrations/{citaId:int}")]
    public async Task<ActionResult<MigrationResultDto>> MigrateCita(int citaId, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _migration.MigrateCitaAsync(citaId, actor, ct));
    }

    [HttpGet("backups")]
    public async Task<ActionResult<List<BackupHistoryDto>>> GetBackups(CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        return Ok(await _backup.GetHistoryAsync(ct));
    }

    [HttpPost("backups/generate")]
    public async Task<IActionResult> GenerateBackup(CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        var (bytes, fileName) = await _backup.GenerateBackupZipAsync(actor, ct);
        return File(bytes, "application/zip", fileName);
    }

    [HttpPost("backups/restore")]
    [RequestSizeLimit(RestoreService.MaxZipBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = RestoreService.MaxZipBytes)]
    public async Task<ActionResult<RestoreResultDto>> RestoreBackup(
        IFormFile? archivo,
        [FromServices] RestoreService restore,
        CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        if (archivo is null || archivo.Length == 0)
        {
            throw new ArgumentException("Seleccione un archivo .zip de respaldo.");
        }
        if (!archivo.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Solo se aceptan respaldos en formato .zip.");
        }

        await using var stream = archivo.OpenReadStream();
        return Ok(await restore.RestoreAsync(stream, archivo.FileName, actor, ct));
    }

    [HttpGet("catalogs")]
    public async Task<ActionResult<AdminCatalogSnapshotDto>> GetCatalogs(CancellationToken ct)
    {
        HttpContext.RequireRole("Admin");
        return Ok(await _catalog.GetSnapshotAsync(ct));
    }

    [HttpPost("catalogs/medicamentos")]
    public async Task<ActionResult<MedicamentoDto>> CreateMedicamento([FromBody] MedicamentoRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _catalog.CreateMedicamentoAsync(req, actor, ct));
    }

    [HttpPut("catalogs/medicamentos/{id:int}")]
    public async Task<ActionResult<MedicamentoDto>> UpdateMedicamento(int id, [FromBody] MedicamentoRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _catalog.UpdateMedicamentoAsync(id, req, actor, ct));
    }

    [HttpDelete("catalogs/medicamentos/{id:int}")]
    public async Task<ActionResult> DeleteMedicamento(int id, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        await _catalog.DeleteMedicamentoAsync(id, actor, ct);
        return Ok(new { message = "Medicamento eliminado." });
    }

    [HttpPost("catalogs/servicios")]
    public async Task<ActionResult<ServicioDto>> CreateServicio([FromBody] ServicioRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _catalog.CreateServicioAsync(req, actor, ct));
    }

    [HttpPut("catalogs/servicios/{id:int}")]
    public async Task<ActionResult<ServicioDto>> UpdateServicio(int id, [FromBody] ServicioRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _catalog.UpdateServicioAsync(id, req, actor, ct));
    }

    [HttpDelete("catalogs/servicios/{id:int}")]
    public async Task<ActionResult> DeleteServicio(int id, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        await _catalog.DeleteServicioAsync(id, actor, ct);
        return Ok(new { message = "Servicio eliminado." });
    }

    [HttpPost("catalogs/veterinarios")]
    public async Task<ActionResult<VeterinarioDto>> CreateVeterinario([FromBody] VeterinarioRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _catalog.CreateVeterinarioAsync(req, actor, ct));
    }

    [HttpPut("catalogs/veterinarios/{id:int}")]
    public async Task<ActionResult<VeterinarioDto>> UpdateVeterinario(int id, [FromBody] VeterinarioRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _catalog.UpdateVeterinarioAsync(id, req, actor, ct));
    }

    [HttpDelete("catalogs/veterinarios/{id:int}")]
    public async Task<ActionResult> DeleteVeterinario(int id, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        await _catalog.DeleteVeterinarioAsync(id, actor, ct);
        return Ok(new { message = "Veterinario eliminado." });
    }

    [HttpPost("catalogs/especies")]
    public async Task<ActionResult<EspecieDto>> CreateEspecie([FromBody] EspecieRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _catalog.CreateEspecieAsync(req, actor, ct));
    }

    [HttpPost("catalogs/razas")]
    public async Task<ActionResult<RazaDto>> CreateRaza([FromBody] RazaRequest req, CancellationToken ct)
    {
        var actor = HttpContext.RequireRole("Admin");
        return Ok(await _catalog.CreateRazaAsync(req, actor, ct));
    }
}
