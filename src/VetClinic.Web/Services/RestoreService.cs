using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Dapper;
using MongoDB.Driver;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

/// <summary>
/// Restaura un respaldo .zip generado por <see cref="BackupService"/>.
/// - PostgreSQL: reemplaza catálogos y operación clínica dentro de UNA transacción (todo o nada).
///   No toca usuarios existentes, sesiones, auditoría ni historial de backups (la bitácora nunca se borra).
///   Los usuarios del respaldo que ya no existan se recrean DESACTIVADOS con contraseña aleatoria
///   (el .zip no guarda password_hash), y el Admin debe reactivarlos asignando nueva contraseña.
/// - MongoDB: reemplaza la colección expedientes_clinicos. auditoria_logs no se sobrescribe.
/// </summary>
public sealed class RestoreService
{
    public const long MaxZipBytes = 50L * 1024 * 1024;          // 50 MB subido
    private const long MaxEntryBytes = 200L * 1024 * 1024;      // 200 MB descomprimido por archivo (anti zip-bomb)

    // Orden de inserción respetando llaves foráneas (padres primero).
    private static readonly string[] InsertOrder =
    [
        "especies", "razas", "duenos", "mascotas", "veterinarios", "especialidades",
        "veterinario_especialidad", "medicamentos", "servicios", "citas", "recetas",
        "cita_servicio", "pagos"
    ];

    // Tablas con columna SERIAL "id" cuyo contador hay que reajustar tras insertar ids explícitos.
    private static readonly string[] SerialTables =
    [
        "especies", "razas", "duenos", "mascotas", "veterinarios", "especialidades",
        "medicamentos", "servicios", "citas", "recetas", "cita_servicio", "pagos", "usuarios"
    ];

    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly AuditService _audit;
    private readonly ILogger<RestoreService> _logger;

    public RestoreService(PostgresConnectionFactory pg, MongoContext mongo, AuditService audit, ILogger<RestoreService> logger)
    {
        _pg = pg;
        _mongo = mongo;
        _audit = audit;
        _logger = logger;
    }

    public async Task<RestoreResultDto> RestoreAsync(Stream zipStream, string originalFileName, UserSessionContext actor, CancellationToken ct = default)
    {
        Dictionary<string, string> entries;
        try
        {
            entries = ReadEntries(zipStream);
        }
        catch (InvalidDataException)
        {
            throw new ArgumentException("El archivo no es un .zip válido.");
        }

        if (!entries.ContainsKey("manifest.json"))
        {
            throw new ArgumentException("El .zip no contiene manifest.json; no parece un respaldo de VetClinic.");
        }

        var result = new RestoreResultDto { ArchivoNombre = Path.GetFileName(originalFileName) };
        var hasSql = InsertOrder.All(t => entries.ContainsKey($"postgres/{t}.json"));
        var hasNosql = entries.ContainsKey("mongodb/expedientes_clinicos.json");

        if (!hasSql && !hasNosql)
        {
            throw new ArgumentException("El respaldo no contiene datos restaurables de PostgreSQL ni de MongoDB.");
        }

        if (hasSql)
        {
            await RestorePostgresAsync(entries, result, ct);
        }

        if (hasNosql)
        {
            await RestoreMongoAsync(entries["mongodb/expedientes_clinicos.json"], result, ct);
        }

        var detalle = $"Restauración desde {result.ArchivoNombre}: " +
                      (result.PostgresRestaurado ? $"PostgreSQL ({result.FilasSql} filas, {result.UsuariosRecreados} usuarios recreados desactivados)" : "PostgreSQL omitido") +
                      "; " +
                      (result.MongoRestaurado ? $"MongoDB ({result.ExpedientesMongo} expedientes)" : "MongoDB omitido") + ".";

        await _audit.LogAsync(actor.UserId, actor.Rol, "Sistema", "RESTORE", detalle, ct);
        return result;
    }

    private async Task RestorePostgresAsync(Dictionary<string, string> entries, RestoreResultDto result, CancellationToken ct)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // 1. Guardar vínculo usuario -> veterinario (al borrar veterinarios, usuarios.veterinario_id queda NULL por ON DELETE SET NULL).
        await conn.ExecuteAsync(
            "CREATE TEMP TABLE _vet_map ON COMMIT DROP AS SELECT id, veterinario_id FROM usuarios;", transaction: tx);

        // 2. Borrar en orden inverso de dependencias (hijos primero).
        foreach (var table in Enumerable.Reverse(InsertOrder))
        {
            await conn.ExecuteAsync($"DELETE FROM {table};", transaction: tx);
        }

        var usuariosJson = entries.GetValueOrDefault("postgres/usuarios.json") ?? "[]";
        var randomHash = BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)));

        // 3. Insertar tablas. Los nombres vienen de la lista fija InsertOrder (nunca del archivo), los datos van como parámetro.
        foreach (var table in InsertOrder)
        {
            if (table == "pagos")
            {
                // Antes de pagos: recrear usuarios del respaldo que ya no existan (pagos.usuario_id -> usuarios).
                result.UsuariosRecreados = await conn.ExecuteAsync(
                    @"INSERT INTO usuarios (id, email, password_hash, rol, veterinario_id, activo, creado_en)
                      SELECT r.id, r.email, @Hash, r.rol, NULL, FALSE, COALESCE(r.creado_en, NOW())
                      FROM json_populate_recordset(NULL::usuarios, @Json::json) r
                      WHERE NOT EXISTS (SELECT 1 FROM usuarios u WHERE u.id = r.id OR LOWER(u.email) = LOWER(r.email));",
                    new { Hash = randomHash, Json = usuariosJson }, tx);
            }

            var json = entries[$"postgres/{table}.json"];
            result.FilasSql += await conn.ExecuteAsync(
                $"INSERT INTO {table} SELECT * FROM json_populate_recordset(NULL::{table}, @Json::json);",
                new { Json = json }, tx);
        }

        // 4. Restablecer vínculo usuario -> veterinario: primero el que tenían, luego el del respaldo.
        await conn.ExecuteAsync(
            @"UPDATE usuarios u SET veterinario_id = m.veterinario_id
              FROM _vet_map m
              WHERE u.id = m.id AND m.veterinario_id IS NOT NULL
                AND EXISTS (SELECT 1 FROM veterinarios v WHERE v.id = m.veterinario_id);", transaction: tx);
        await conn.ExecuteAsync(
            @"UPDATE usuarios u SET veterinario_id = r.veterinario_id
              FROM json_populate_recordset(NULL::usuarios, @Json::json) r
              WHERE u.id = r.id AND r.veterinario_id IS NOT NULL
                AND EXISTS (SELECT 1 FROM veterinarios v WHERE v.id = r.veterinario_id);",
            new { Json = usuariosJson }, tx);

        // 5. Reajustar contadores SERIAL para que los próximos INSERT no choquen con ids restaurados.
        foreach (var table in SerialTables)
        {
            await conn.ExecuteAsync(
                $"SELECT setval(pg_get_serial_sequence('{table}', 'id'), COALESCE((SELECT MAX(id) FROM {table}), 1), (SELECT COUNT(*) > 0 FROM {table}));",
                transaction: tx);
        }

        await tx.CommitAsync(ct);
        result.PostgresRestaurado = true;
    }

    private async Task RestoreMongoAsync(string json, RestoreResultDto result, CancellationToken ct)
    {
        var docs = JsonSerializer.Deserialize<List<ExpedienteClinicoDoc>>(json)
                   ?? throw new ArgumentException("mongodb/expedientes_clinicos.json tiene un formato inválido.");

        await _mongo.Expedientes.DeleteManyAsync(FilterDefinition<ExpedienteClinicoDoc>.Empty, ct);
        if (docs.Count > 0)
        {
            await _mongo.Expedientes.InsertManyAsync(docs, cancellationToken: ct);
        }

        result.ExpedientesMongo = docs.Count;
        result.MongoRestaurado = true;
    }

    private static Dictionary<string, string> ReadEntries(Stream zipStream)
    {
        var entries = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var entry in archive.Entries)
        {
            // Solo se leen por nombre en memoria: nunca se extraen a disco (sin riesgo de "zip slip").
            if (!entry.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            if (entry.Length > MaxEntryBytes)
            {
                throw new ArgumentException($"El archivo {entry.FullName} dentro del .zip es demasiado grande.");
            }

            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            entries[entry.FullName.Replace('\\', '/')] = reader.ReadToEnd();
        }
        return entries;
    }
}

public sealed class RestoreResultDto
{
    public string ArchivoNombre { get; set; } = string.Empty;
    public bool PostgresRestaurado { get; set; }
    public bool MongoRestaurado { get; set; }
    public int FilasSql { get; set; }
    public int UsuariosRecreados { get; set; }
    public int ExpedientesMongo { get; set; }
}
