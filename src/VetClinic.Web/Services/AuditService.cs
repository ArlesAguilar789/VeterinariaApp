using System.Text;
using Dapper;
using MongoDB.Driver;
using Npgsql;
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

        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);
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
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                _logger.LogWarning(ex, "PostgreSQL no disponible al registrar auditoría; se guardará en MongoDB Atlas.");
            }
        }

        if (!_mongo.IsRecentlyDown)
        {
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
                _mongo.MarkHealthy();
            }
            catch (Exception ex)
            {
                _mongo.MarkDown();
                _logger.LogWarning(ex, "No se pudo replicar el evento de auditoría en MongoDB Atlas.");
            }
        }
    }

    public async Task<List<AuditoriaRecordDto>> QueryAsync(AuditoriaFilter filter, CancellationToken ct = default)
    {
        DateTime? desdeUtc = filter.FechaDesde?.Date is DateTime d1
            ? DateTime.SpecifyKind(d1, DateTimeKind.Local).ToUniversalTime()
            : null;
        DateTime? hastaUtc = filter.FechaHasta?.Date is DateTime d2
            ? DateTime.SpecifyKind(d2.AddDays(1), DateTimeKind.Local).ToUniversalTime()
            : null;
        var baseDatos = string.IsNullOrWhiteSpace(filter.BaseDatos) ? null : filter.BaseDatos.Trim();

        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);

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

                _pg.MarkHealthy();
                return rows.ToList();
            }
            catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException)
            {
                _pg.MarkDown();
                _logger.LogWarning(ex, "PostgreSQL no disponible al consultar auditoría. Usando MongoDB Atlas.");
            }
        }

        return await QueryMongoAuditAsync(desdeUtc, hastaUtc, filter.UsuarioId, baseDatos, ct);
    }

    private async Task<List<AuditoriaRecordDto>> QueryMongoAuditAsync(
        DateTime? desdeUtc,
        DateTime? hastaUtc,
        int? usuarioId,
        string? baseDatos,
        CancellationToken ct)
    {
        var fb = Builders<AuditoriaLogMongo>.Filter;
        var filters = new List<FilterDefinition<AuditoriaLogMongo>>();

        if (desdeUtc.HasValue)
            filters.Add(fb.Gte(x => x.FechaHora, desdeUtc.Value));
        if (hastaUtc.HasValue)
            filters.Add(fb.Lt(x => x.FechaHora, hastaUtc.Value));
        if (usuarioId.HasValue)
            filters.Add(fb.Eq(x => x.UsuarioId, usuarioId.Value));
        if (baseDatos is not null)
            filters.Add(fb.Eq(x => x.BaseDatos, baseDatos));

        var combined = filters.Count > 0 ? fb.And(filters) : fb.Empty;

        try
        {
            var docs = await _mongo.AuditoriaLogs
                .Find(combined)
                .SortByDescending(x => x.FechaHora)
                .Limit(500)
                .ToListAsync(ct);

            var users = await _mongo.UsuariosAuth
                .Find(Builders<UsuarioAuthMongo>.Filter.Empty)
                .ToListAsync(ct);
            _mongo.MarkHealthy();

            var emailById = users
                .GroupBy(u => u.SqlId)
                .ToDictionary(g => g.Key, g => g.First().Email);

            return docs.Select((d, idx) => new AuditoriaRecordDto
            {
                Id = idx + 1,
                FechaHora = d.FechaHora,
                UsuarioId = d.UsuarioId,
                UsuarioEmail = d.UsuarioId.HasValue && emailById.TryGetValue(d.UsuarioId.Value, out var email)
                    ? email
                    : null,
                Rol = d.Rol,
                BaseDatos = d.BaseDatos,
                Accion = d.Accion,
                Detalle = d.Detalle
            }).ToList();
        }
        catch (Exception ex) when (ex is MongoDB.Driver.MongoException or TimeoutException)
        {
            _mongo.MarkDown();
            throw;
        }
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
        // Anti "CSV injection": Excel ejecuta como fórmula lo que empieza con = + - @ (o tab).
        if (clean.Length > 0 && "=+-@\t".Contains(clean[0]) && !decimal.TryParse(clean, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            clean = "'" + clean;
        }
        if (clean.Contains(',') || clean.Contains('"'))
        {
            return $"\"{clean.Replace("\"", "\"\"")}\"";
        }
        return clean;
    }
}
