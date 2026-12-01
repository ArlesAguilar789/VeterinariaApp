using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dapper;
using MongoDB.Bson;
using MongoDB.Driver;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class BackupService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly AuditService _audit;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public BackupService(PostgresConnectionFactory pg, MongoContext mongo, AuditService audit)
    {
        _pg = pg;
        _mongo = mongo;
        _audit = audit;
    }

    public async Task<List<BackupHistoryDto>> GetHistoryAsync(CancellationToken ct = default)
    {
        if (_pg.IsRecentlyDown)
        {
            return [];
        }

        try
        {
            await using var conn = await _pg.OpenFastConnectionAsync(ct);
            var rows = await conn.QueryAsync<BackupHistoryDto>(
                @"SELECT b.id, b.usuario_id, u.email AS UsuarioEmail, b.fecha_hora, b.archivo_nombre, b.incluye_sql, b.incluye_nosql
                  FROM historial_backups b
                  INNER JOIN usuarios u ON u.id = b.usuario_id
                  ORDER BY b.fecha_hora DESC
                  LIMIT 50;");
            _pg.MarkHealthy();
            return rows.ToList();
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException)
        {
            _pg.MarkDown();
            return [];
        }
    }

    public async Task<(byte[] ZipBytes, string FileName)> GenerateBackupZipAsync(UserSessionContext actor, CancellationToken ct = default)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var fileName = $"vetclinic-backup-{stamp}.zip";

        var sqlTables = new Dictionary<string, string>
        {
            ["especies"] = "SELECT * FROM especies ORDER BY id",
            ["razas"] = "SELECT * FROM razas ORDER BY id",
            ["duenos"] = "SELECT * FROM duenos ORDER BY id",
            ["mascotas"] = "SELECT * FROM mascotas ORDER BY id",
            ["veterinarios"] = "SELECT * FROM veterinarios ORDER BY id",
            ["especialidades"] = "SELECT * FROM especialidades ORDER BY id",
            ["veterinario_especialidad"] = "SELECT * FROM veterinario_especialidad ORDER BY veterinario_id, especialidad_id",
            ["usuarios"] = "SELECT id, email, rol, veterinario_id, activo, creado_en FROM usuarios ORDER BY id",
            ["citas"] = "SELECT * FROM citas ORDER BY id",
            ["medicamentos"] = "SELECT * FROM medicamentos ORDER BY id",
            ["recetas"] = "SELECT * FROM recetas ORDER BY id",
            ["servicios"] = "SELECT * FROM servicios ORDER BY id",
            ["cita_servicio"] = "SELECT * FROM cita_servicio ORDER BY id",
            ["pagos"] = "SELECT * FROM pagos ORDER BY id",
            ["auditoria"] = "SELECT * FROM auditoria ORDER BY id",
            ["historial_backups"] = "SELECT * FROM historial_backups ORDER BY id"
        };

        var sqlPayloads = new Dictionary<string, (int Count, string Json)>();
        var incluyeSql = false;

        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);
                foreach (var (table, sql) in sqlTables)
                {
                    var rows = (await conn.QueryAsync(sql)).ToList();
                    sqlPayloads[table] = (rows.Count, JsonSerializer.Serialize(rows, JsonOptions));
                }
                _pg.MarkHealthy();
                incluyeSql = true;
            }
            catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException)
            {
                _pg.MarkDown();
                sqlPayloads.Clear();
                incluyeSql = false;
            }
        }

        List<ExpedienteClinicoDoc> expedientes = [];
        List<AuditoriaLogMongo> auditLogsMongo = [];
        var incluyeNosql = false;

        if (!_mongo.IsRecentlyDown)
        {
            try
            {
                expedientes = await _mongo.Expedientes.Find(FilterDefinition<ExpedienteClinicoDoc>.Empty).ToListAsync(ct);
                auditLogsMongo = await _mongo.AuditoriaLogs.Find(FilterDefinition<AuditoriaLogMongo>.Empty).ToListAsync(ct);
                _mongo.MarkHealthy();
                incluyeNosql = true;
            }
            catch (Exception ex) when (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
                incluyeNosql = false;
            }
        }

        if (!incluyeSql && !incluyeNosql)
        {
            throw new InvalidOperationException("Ninguna base de datos está disponible para respaldar.");
        }

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (table, (_, json)) in sqlPayloads)
            {
                await AddJsonEntryAsync(archive, $"postgres/{table}.json", json, ct);
            }

            if (incluyeNosql)
            {
                await AddJsonEntryAsync(
                    archive,
                    "mongodb/expedientes_clinicos.json",
                    JsonSerializer.Serialize(expedientes, JsonOptions),
                    ct);

                await AddJsonEntryAsync(
                    archive,
                    "mongodb/auditoria_logs.json",
                    JsonSerializer.Serialize(auditLogsMongo, JsonOptions),
                    ct);
            }

            var manifest = new
            {
                generated_at_utc = DateTime.UtcNow,
                generated_by = actor.Email,
                incluye_sql = incluyeSql,
                incluye_nosql = incluyeNosql,
                security_note = "postgres/usuarios.json omite password_hash por seguridad; tras una restauracion sera necesario restablecer contrasenas o generar un respaldo cifrado.",
                postgres_tables = sqlPayloads.ToDictionary(kv => kv.Key, kv => kv.Value.Count),
                mongodb_collections = incluyeNosql
                    ? new
                    {
                        expedientes_clinicos = expedientes.Count,
                        auditoria_logs = auditLogsMongo.Count
                    }
                    : null
            };
            await AddJsonEntryAsync(archive, "manifest.json", JsonSerializer.Serialize(manifest, JsonOptions), ct);
        }

        if (incluyeSql)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);
                await conn.ExecuteAsync(
                    @"INSERT INTO historial_backups (usuario_id, archivo_nombre, incluye_sql, incluye_nosql)
                      VALUES (@UserId, @FileName, @IncluyeSql, @IncluyeNosql);",
                    new
                    {
                        UserId = actor.UserId,
                        FileName = fileName,
                        IncluyeSql = incluyeSql,
                        IncluyeNosql = incluyeNosql
                    });
            }
            catch (Exception ex) when (ex is Npgsql.NpgsqlException or TimeoutException)
            {
                _pg.MarkDown();
            }
        }

        var auditDb = (incluyeSql, incluyeNosql) switch
        {
            (true, true) => "Sistema",
            (true, false) => "PostgreSQL",
            _ => "MongoDB"
        };
        var scopeDesc = (incluyeSql, incluyeNosql) switch
        {
            (true, true) => "tablas PostgreSQL y colecciones MongoDB",
            (true, false) => "solo tablas PostgreSQL (MongoDB no disponible)",
            _ => "solo colecciones MongoDB (PostgreSQL no disponible)"
        };

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            auditDb,
            "BACKUP",
            $"Respaldo generado ({fileName}) con {scopeDesc}.",
            ct);

        return (ms.ToArray(), fileName);
    }

    private static async Task AddJsonEntryAsync(ZipArchive archive, string entryPath, string json, CancellationToken ct)
    {
        var entry = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(json);
        await stream.WriteAsync(bytes, ct);
    }
}
