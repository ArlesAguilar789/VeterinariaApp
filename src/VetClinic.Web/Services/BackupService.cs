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
        await using var conn = await _pg.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<BackupHistoryDto>(
            @"SELECT b.id, b.usuario_id, u.email AS UsuarioEmail, b.fecha_hora, b.archivo_nombre, b.incluye_sql, b.incluye_nosql
              FROM historial_backups b
              INNER JOIN usuarios u ON u.id = b.usuario_id
              ORDER BY b.fecha_hora DESC
              LIMIT 50;");
        return rows.ToList();
    }

    public async Task<(byte[] ZipBytes, string FileName)> GenerateBackupZipAsync(UserSessionContext actor, CancellationToken ct = default)
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
        var fileName = $"vetclinic-backup-{stamp}.zip";

        await using var conn = await _pg.OpenConnectionAsync(ct);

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

        var expedientes = await _mongo.Expedientes.Find(FilterDefinition<ExpedienteClinicoDoc>.Empty).ToListAsync(ct);
        var auditLogsMongo = await _mongo.AuditoriaLogs.Find(FilterDefinition<AuditoriaLogMongo>.Empty).ToListAsync(ct);

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var tableCounts = new Dictionary<string, int>();

            foreach (var (table, sql) in sqlTables)
            {
                var rows = (await conn.QueryAsync(sql)).ToList();
                tableCounts[table] = rows.Count;
                await AddJsonEntryAsync(archive, $"postgres/{table}.json", JsonSerializer.Serialize(rows, JsonOptions), ct);
            }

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

            var manifest = new
            {
                generated_at_utc = DateTime.UtcNow,
                generated_by = actor.Email,
                security_note = "postgres/usuarios.json omite password_hash por seguridad; tras una restauracion sera necesario restablecer contrasenas o generar un respaldo cifrado.",
                postgres_tables = tableCounts,
                mongodb_collections = new
                {
                    expedientes_clinicos = expedientes.Count,
                    auditoria_logs = auditLogsMongo.Count
                }
            };
            await AddJsonEntryAsync(archive, "manifest.json", JsonSerializer.Serialize(manifest, JsonOptions), ct);
        }

        await conn.ExecuteAsync(
            @"INSERT INTO historial_backups (usuario_id, archivo_nombre, incluye_sql, incluye_nosql)
              VALUES (@UserId, @FileName, TRUE, TRUE);",
            new { UserId = actor.UserId, FileName = fileName });

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "Sistema",
            "BACKUP",
            $"Respaldo completo generado ({fileName}) con tablas PostgreSQL y colecciones MongoDB.",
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
