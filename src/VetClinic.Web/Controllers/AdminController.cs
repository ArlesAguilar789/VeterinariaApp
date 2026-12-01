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
    private readonly PostgresConnectionFactory _pg;

    public AdminController(
        MonitorService monitor,
        AuthService auth,
        AuditService audit,
        MigrationService migration,
        BackupService backup,
        PostgresConnectionFactory pg)
    {
        _monitor = monitor;
        _auth = auth;
        _audit = audit;
        _migration = migration;
        _backup = backup;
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
        await using var conn = await _pg.OpenConnectionAsync(ct);
        var vets = await conn.QueryAsync<VeterinarioDto>(
            "SELECT id, nombre, apellido, cedula FROM veterinarios ORDER BY nombre, apellido;");
        return Ok(vets.ToList());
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
}
