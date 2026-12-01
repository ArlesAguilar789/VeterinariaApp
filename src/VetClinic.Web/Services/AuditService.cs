using System.Text;
using Dapper;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class AuditService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly ILogger<AuditService> _logger;

    public AuditService(
        PostgresConnectionFactory pg,
        MongoContext mongo,
        ILogger<AuditService> logger)
    {
        _pg = pg;
        _mongo = mongo;
        _logger = logger;
    }

    public async Task LogAsync(
        int? usuarioId,
        string? rol,
        string baseDatos,
        string accion,
        string detalle,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;

        await using (var conn = await _pg.OpenConnectionAsync(ct))
        {
            await conn.ExecuteAsync(
                @"INSERT INTO auditoria (fecha_hora, usuario_id, rol, base_datos, accion, detalle)
                  VALUES (@FechaHora, @UsuarioId, @Rol, @BaseDatos, @Accion, @Detalle);",
                new
                {
                    FechaHora = now,
                    UsuarioId = usuarioId,
                    Rol = rol,
                    BaseDatos = baseDatos,
                    Accion = accion,
                    Detalle = detalle
                });
        }

        try
        {
            await _mongo.AuditoriaLogs.InsertOneAsync(
                new AuditoriaLogMongo
                {
                    FechaHora = now,
                    UsuarioId = usuarioId,
                    Rol = rol,
                    BaseDatos = baseDatos,
                    Accion = accion,
                    Detalle = detalle
                },
                cancellationToken: ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudo replicar el evento de auditoría en MongoDB Atlas.");
        }
    }

    public async Task<List<AuditoriaRecordDto>> QueryAsync(AuditoriaFilter filter, CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);

        DateTime? desdeUtc = filter.FechaDesde?.Date is DateTime d1
            ? DateTime.SpecifyKind(d1, DateTimeKind.Local).ToUniversalTime()
            : null;
        DateTime? hastaUtc = filter.FechaHasta?.Date is DateTime d2
            ? DateTime.SpecifyKind(d2.AddDays(1), DateTimeKind.Local).ToUniversalTime()
            : null;
        var baseDatos = string.IsNullOrWhiteSpace(filter.BaseDatos) ? null : filter.BaseDatos.Trim();

        var where = new List<string>();
        var dp = new DynamicParameters();

        if (desdeUtc.HasValue)
        {
            where.Add("a.fecha_hora >= @Desde");
            dp.Add("Desde", desdeUtc.Value);
        }
        if (hastaUtc.HasValue)
        {
            where.Add("a.fecha_hora < @Hasta");
            dp.Add("Hasta", hastaUtc.Value);
        }
        if (filter.UsuarioId.HasValue)
        {
            where.Add("a.usuario_id = @UsuarioId");
            dp.Add("UsuarioId", filter.UsuarioId.Value);
        }
        if (baseDatos is not null)
        {
            where.Add("a.base_datos = @BaseDatos");
            dp.Add("BaseDatos", baseDatos);
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : string.Empty;

        var rows = await conn.QueryAsync<AuditoriaRecordDto>(
            $@"SELECT a.id, a.fecha_hora, a.usuario_id, u.email AS UsuarioEmail, a.rol, a.base_datos, a.accion, a.detalle
               FROM auditoria a
               LEFT JOIN usuarios u ON u.id = a.usuario_id
               {whereSql}
               ORDER BY a.fecha_hora DESC, a.id DESC
               LIMIT 500;",
            dp);

        return rows.ToList();
    }

    public async Task<byte[]> ExportCsvAsync(AuditoriaFilter filter, CancellationToken ct = default)
    {
        var records = await QueryAsync(filter, ct);
        var sb = new StringBuilder();
        sb.AppendLine("ID,FechaHoraUTC,UsuarioID,UsuarioEmail,Rol,BaseDatos,Accion,Detalle");

        foreach (var r in records)
        {
            sb.Append(r.Id).Append(',')
              .Append(CsvEscape(r.FechaHora.ToString("O"))).Append(',')
              .Append(r.UsuarioId?.ToString() ?? string.Empty).Append(',')
              .Append(CsvEscape(r.UsuarioEmail ?? string.Empty)).Append(',')
              .Append(CsvEscape(r.Rol ?? string.Empty)).Append(',')
              .Append(CsvEscape(r.BaseDatos)).Append(',')
              .Append(CsvEscape(r.Accion)).Append(',')
              .AppendLine(CsvEscape(r.Detalle));
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string CsvEscape(string value)
    {
        var clean = value.Replace("\r", " ").Replace("\n", " ");
        if (clean.Contains(',') || clean.Contains('"'))
        {
            return $"\"{clean.Replace("\"", "\"\"")}\"";
        }
        return clean;
    }
}
