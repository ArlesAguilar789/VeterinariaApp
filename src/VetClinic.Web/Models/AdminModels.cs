namespace VetClinic.Web.Models;

public sealed class ConnectionStatusDto
{
    public bool Connected { get; set; }
    public long LatencyMs { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public DateTime CheckedAtUtc { get; set; }
}

public sealed class MonitorDashboardDto
{
    public ConnectionStatusDto Postgres { get; set; } = new();
    public ConnectionStatusDto Mongo { get; set; } = new();
    public int CitasHoy { get; set; }
    public int UsuariosActivos { get; set; }
    public int SesionesActivas { get; set; }
    public long RegistrosSql { get; set; }
    public long DocumentosNoSql { get; set; }
    public int PendientesMigrar { get; set; }
}

public sealed class AuditoriaRecordDto
{
    public long Id { get; set; }
    public DateTime FechaHora { get; set; }
    public int? UsuarioId { get; set; }
    public string? UsuarioEmail { get; set; }
    public string? Rol { get; set; }
    public string BaseDatos { get; set; } = string.Empty;
    public string Accion { get; set; } = string.Empty;
    public string Detalle { get; set; } = string.Empty;
}

public sealed class AuditoriaFilter
{
    public DateTime? FechaDesde { get; set; }
    public DateTime? FechaHasta { get; set; }
    public int? UsuarioId { get; set; }
    public string? BaseDatos { get; set; }
}

public sealed class PendingMigrationDto
{
    public int CitaId { get; set; }
    public DateTime FechaHora { get; set; }
    public string MascotaNombre { get; set; } = string.Empty;
    public string EspecieRaza { get; set; } = string.Empty;
    public string DuenoNombre { get; set; } = string.Empty;
    public string VeterinarioNombre { get; set; } = string.Empty;
    public string Motivo { get; set; } = string.Empty;
    public string? Diagnostico { get; set; }
    public int TotalRecetas { get; set; }
    public int TotalServicios { get; set; }
}

public sealed class MigrationResultDto
{
    public int CitaId { get; set; }
    public string MongoDocumentId { get; set; } = string.Empty;
    public string Mensaje { get; set; } = string.Empty;
}

public sealed class BackupHistoryDto
{
    public int Id { get; set; }
    public int UsuarioId { get; set; }
    public string UsuarioEmail { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }
    public string ArchivoNombre { get; set; } = string.Empty;
    public bool IncluyeSql { get; set; }
    public bool IncluyeNosql { get; set; }
}
