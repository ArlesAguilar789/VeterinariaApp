using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;
using VetClinic.Web.Data;
using VetClinic.Web.Middleware;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class QueryService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;

    private static readonly QueryDatasetOptionDto[] AllDatasets =
    [
        new() { Id = "citas", Label = "Citas y Atenciones", Engine = "PostgreSQL" },
        new() { Id = "mascotas", Label = "Animales y Dueños", Engine = "PostgreSQL" },
        new() { Id = "pagos", Label = "Pagos y Cobros", Engine = "PostgreSQL" },
        new() { Id = "recetas", Label = "Recetas Médicas", Engine = "PostgreSQL" },
        new() { Id = "servicios", Label = "Servicios Aplicados", Engine = "PostgreSQL" },
        new() { Id = "expedientes", Label = "Expedientes Clínicos", Engine = "MongoDB" }
    ];

    private static readonly Dictionary<string, string[]> RoleAllowedDatasets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Admin"] = ["citas", "mascotas", "pagos", "recetas", "servicios", "expedientes"],
        ["Recepcionista"] = ["citas", "mascotas", "pagos"],
        ["Doctor"] = ["citas", "recetas", "expedientes"]
    };

    public QueryService(PostgresConnectionFactory pg, MongoContext mongo)
    {
        _pg = pg;
        _mongo = mongo;
    }

    public async Task<QueryMetadataDto> GetMetadataAsync(UserSessionContext actor, CancellationToken ct = default)
    {
        var allowed = GetAllowedDatasetIds(actor.Rol);

        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);

                var veterinarios = (await conn.QueryAsync<VeterinarioDto>(
                    "SELECT id, nombre, apellido, cedula FROM veterinarios ORDER BY nombre, apellido;")).ToList();
                var especies = (await conn.QueryAsync<EspecieDto>(
                    "SELECT id, nombre FROM especies ORDER BY nombre;")).ToList();
                var razas = (await conn.QueryAsync<RazaDto>(
                    @"SELECT r.id, r.especie_id, e.nombre AS EspecieNombre, r.nombre
                      FROM razas r INNER JOIN especies e ON e.id = r.especie_id
                      ORDER BY e.nombre, r.nombre;")).ToList();
                var medicamentos = (await conn.QueryAsync<MedicamentoDto>(
                    "SELECT id, nombre, presentacion, stock FROM medicamentos ORDER BY nombre;")).ToList();
                var servicios = (await conn.QueryAsync<ServicioDto>(
                    "SELECT id, nombre, precio_base FROM servicios ORDER BY nombre;")).ToList();

                return new QueryMetadataDto
                {
                    Rol = actor.Rol,
                    LockedVeterinarioId = actor.Rol == "Doctor" ? actor.VeterinarioId : null,
                    Datasets = AllDatasets.Where(d => allowed.Contains(d.Id)).ToList(),
                    Veterinarios = actor.Rol == "Doctor" && actor.VeterinarioId.HasValue
                        ? veterinarios.Where(v => v.Id == actor.VeterinarioId.Value).ToList()
                        : veterinarios,
                    Especies = especies,
                    Razas = razas,
                    Medicamentos = allowed.Contains("recetas") ? medicamentos : [],
                    Servicios = allowed.Contains("servicios") ? servicios : []
                };
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
            }
        }

        // Modo contingencia: PostgreSQL inactivo -> exponer solo consultas MongoDB permitidas al rol.
        return new QueryMetadataDto
        {
            Rol = actor.Rol,
            LockedVeterinarioId = actor.Rol == "Doctor" ? actor.VeterinarioId : null,
            Datasets = AllDatasets.Where(d => allowed.Contains(d.Id) && d.Engine == "MongoDB").ToList()
        };
    }

    public async Task<VisualQueryResultDto> RunAsync(VisualQueryRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        var dataset = (req.Dataset ?? string.Empty).Trim().ToLowerInvariant();
        var allowed = GetAllowedDatasetIds(actor.Rol);
        if (!allowed.Contains(dataset))
        {
            throw new ForbiddenAccessException("Su rol no tiene permiso para consultar esta categoría de datos.");
        }

        int? effectiveVetId = actor.Rol == "Doctor"
            ? actor.VeterinarioId ?? throw new ForbiddenAccessException("Usuario Doctor sin veterinario asignado.")
            : req.VeterinarioId;

        var desdeUtc = req.FechaDesde?.Date is DateTime d1
            ? DateTime.SpecifyKind(d1, DateTimeKind.Local).ToUniversalTime()
            : (DateTime?)null;
        var hastaUtc = req.FechaHasta?.Date is DateTime d2
            ? DateTime.SpecifyKind(d2.AddDays(1), DateTimeKind.Local).ToUniversalTime()
            : (DateTime?)null;

        var texto = string.IsNullOrWhiteSpace(req.Texto) ? null : req.Texto.Trim();

        return dataset switch
        {
            "citas" => await QueryCitasAsync(req, effectiveVetId, desdeUtc, hastaUtc, texto, ct),
            "mascotas" => await QueryMascotasAsync(req, effectiveVetId, desdeUtc, hastaUtc, texto, ct),
            "pagos" => await QueryPagosAsync(req, effectiveVetId, desdeUtc, hastaUtc, texto, ct),
            "recetas" => await QueryRecetasAsync(req, effectiveVetId, desdeUtc, hastaUtc, texto, ct),
            "servicios" => await QueryServiciosAsync(req, effectiveVetId, desdeUtc, hastaUtc, texto, ct),
            "expedientes" => await QueryExpedientesMongoAsync(req, effectiveVetId, desdeUtc, hastaUtc, texto, ct),
            _ => throw new ArgumentException("Categoría de consulta no válida.")
        };
    }

    public async Task<byte[]> ExportCsvAsync(VisualQueryRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        var res = await RunAsync(req, actor, ct);
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", res.Columns.Select(c => CsvEscape(c.Label))));

        foreach (var row in res.Rows)
        {
            var cells = res.Columns.Select(col =>
            {
                row.TryGetValue(col.Key, out var val);
                return CsvEscape(FormatCsvValue(val, col.Type));
            });
            sb.AppendLine(string.Join(",", cells));
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static string[] GetAllowedDatasetIds(string rol)
    {
        return RoleAllowedDatasets.TryGetValue(rol, out var ids)
            ? ids
            : throw new ForbiddenAccessException("Rol sin acceso a consultas.");
    }

    private async Task<VisualQueryResultDto> QueryCitasAsync(
        VisualQueryRequest req, int? vetId, DateTime? desdeUtc, DateTime? hastaUtc, string? texto, CancellationToken ct)
    {
        var where = new List<string>();
        var dp = new DynamicParameters();

        if (desdeUtc.HasValue) { where.Add("c.fecha_hora >= @Desde"); dp.Add("Desde", desdeUtc.Value); }
        if (hastaUtc.HasValue) { where.Add("c.fecha_hora < @Hasta"); dp.Add("Hasta", hastaUtc.Value); }
        if (vetId.HasValue) { where.Add("c.veterinario_id = @VetId"); dp.Add("VetId", vetId.Value); }
        if (req.EspecieId.HasValue) { where.Add("e.id = @EspecieId"); dp.Add("EspecieId", req.EspecieId.Value); }
        if (req.RazaId.HasValue) { where.Add("r.id = @RazaId"); dp.Add("RazaId", req.RazaId.Value); }
        if (!string.IsNullOrWhiteSpace(req.Sexo)) { where.Add("m.sexo = @Sexo"); dp.Add("Sexo", req.Sexo.Trim()); }
        if (!string.IsNullOrWhiteSpace(req.Estado)) { where.Add("c.estado = @Estado"); dp.Add("Estado", req.Estado.Trim()); }
        if (req.MigradoNosql.HasValue) { where.Add("c.migrado_nosql = @Migrado"); dp.Add("Migrado", req.MigradoNosql.Value); }
        if (texto is not null)
        {
            where.Add("(m.nombre ILIKE @Txt OR d.nombre ILIKE @Txt OR d.apellido ILIKE @Txt OR c.motivo ILIKE @Txt OR COALESCE(c.diagnostico,'') ILIKE @Txt)");
            dp.Add("Txt", $"%{texto}%");
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : string.Empty;
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var rowsRaw = (await conn.QueryAsync(
            $@"SELECT c.id,
                      c.fecha_hora,
                      m.nombre AS mascota,
                      CONCAT(e.nombre, ' · ', r.nombre) AS especie_raza,
                      TRIM(CONCAT(d.nombre, ' ', d.apellido)) AS dueno,
                      TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS veterinario,
                      c.motivo,
                      COALESCE(c.diagnostico, '—') AS diagnostico,
                      c.estado,
                      CASE WHEN c.migrado_nosql THEN 'Migrada' ELSE 'Pendiente' END AS nosql
               FROM citas c
               INNER JOIN mascotas m ON m.id = c.mascota_id
               INNER JOIN duenos d ON d.id = m.dueno_id
               INNER JOIN razas r ON r.id = m.raza_id
               INNER JOIN especies e ON e.id = r.especie_id
               INNER JOIN veterinarios v ON v.id = c.veterinario_id
               {whereSql}
               ORDER BY c.fecha_hora DESC
               LIMIT 250;", dp)).ToList();

        var rows = rowsRaw.Select(r => new Dictionary<string, object?>
        {
            ["id"] = r.id,
            ["fecha_hora"] = r.fecha_hora,
            ["mascota"] = r.mascota,
            ["especie_raza"] = r.especie_raza,
            ["dueno"] = r.dueno,
            ["veterinario"] = r.veterinario,
            ["motivo"] = r.motivo,
            ["diagnostico"] = r.diagnostico,
            ["estado"] = r.estado,
            ["nosql"] = r.nosql
        }).ToList();

        return new VisualQueryResultDto
        {
            Dataset = "citas",
            Engine = "PostgreSQL",
            Total = rows.Count,
            Columns =
            [
                new() { Key = "id", Label = "Cita", Type = "id" },
                new() { Key = "fecha_hora", Label = "Fecha y hora", Type = "date" },
                new() { Key = "mascota", Label = "Mascota", Type = "text" },
                new() { Key = "especie_raza", Label = "Especie y raza", Type = "text" },
                new() { Key = "dueno", Label = "Dueño", Type = "text" },
                new() { Key = "veterinario", Label = "Veterinario", Type = "text" },
                new() { Key = "motivo", Label = "Motivo", Type = "text" },
                new() { Key = "diagnostico", Label = "Diagnóstico", Type = "text" },
                new() { Key = "estado", Label = "Estado", Type = "badge" },
                new() { Key = "nosql", Label = "MongoDB", Type = "text" }
            ],
            Rows = rows
        };
    }

    private async Task<VisualQueryResultDto> QueryMascotasAsync(
        VisualQueryRequest req, int? vetId, DateTime? desdeUtc, DateTime? hastaUtc, string? texto, CancellationToken ct)
    {
        var where = new List<string>();
        var dp = new DynamicParameters();

        if (req.EspecieId.HasValue) { where.Add("e.id = @EspecieId"); dp.Add("EspecieId", req.EspecieId.Value); }
        if (req.RazaId.HasValue) { where.Add("r.id = @RazaId"); dp.Add("RazaId", req.RazaId.Value); }
        if (!string.IsNullOrWhiteSpace(req.Sexo)) { where.Add("m.sexo = @Sexo"); dp.Add("Sexo", req.Sexo.Trim()); }

        if (vetId.HasValue || desdeUtc.HasValue || hastaUtc.HasValue)
        {
            var sub = new List<string> { "c.mascota_id = m.id" };
            if (vetId.HasValue) { sub.Add("c.veterinario_id = @VetId"); dp.Add("VetId", vetId.Value); }
            if (desdeUtc.HasValue) { sub.Add("c.fecha_hora >= @Desde"); dp.Add("Desde", desdeUtc.Value); }
            if (hastaUtc.HasValue) { sub.Add("c.fecha_hora < @Hasta"); dp.Add("Hasta", hastaUtc.Value); }
            where.Add($"EXISTS (SELECT 1 FROM citas c WHERE {string.Join(" AND ", sub)})");
        }

        if (texto is not null)
        {
            where.Add("(m.nombre ILIKE @Txt OR d.nombre ILIKE @Txt OR d.apellido ILIKE @Txt OR d.telefono ILIKE @Txt)");
            dp.Add("Txt", $"%{texto}%");
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : string.Empty;
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var rowsRaw = (await conn.QueryAsync(
            $@"SELECT m.id,
                      m.nombre AS mascota,
                      e.nombre AS especie,
                      r.nombre AS raza,
                      m.sexo,
                      TRIM(CONCAT(d.nombre, ' ', d.apellido)) AS dueno,
                      d.telefono,
                      (SELECT COUNT(*) FROM citas c WHERE c.mascota_id = m.id) AS total_citas,
                      (SELECT MAX(c.fecha_hora) FROM citas c WHERE c.mascota_id = m.id) AS ultima_visita
               FROM mascotas m
               INNER JOIN duenos d ON d.id = m.dueno_id
               INNER JOIN razas r ON r.id = m.raza_id
               INNER JOIN especies e ON e.id = r.especie_id
               {whereSql}
               ORDER BY m.id DESC
               LIMIT 250;", dp)).ToList();

        var rows = rowsRaw.Select(r => new Dictionary<string, object?>
        {
            ["id"] = r.id,
            ["mascota"] = r.mascota,
            ["especie"] = r.especie,
            ["raza"] = r.raza,
            ["sexo"] = r.sexo,
            ["dueno"] = r.dueno,
            ["telefono"] = r.telefono,
            ["total_citas"] = r.total_citas,
            ["ultima_visita"] = r.ultima_visita
        }).ToList();

        return new VisualQueryResultDto
        {
            Dataset = "mascotas",
            Engine = "PostgreSQL",
            Total = rows.Count,
            Columns =
            [
                new() { Key = "id", Label = "ID", Type = "id" },
                new() { Key = "mascota", Label = "Mascota", Type = "text" },
                new() { Key = "especie", Label = "Especie", Type = "text" },
                new() { Key = "raza", Label = "Raza", Type = "text" },
                new() { Key = "sexo", Label = "Sexo", Type = "text" },
                new() { Key = "dueno", Label = "Dueño", Type = "text" },
                new() { Key = "telefono", Label = "Teléfono", Type = "text" },
                new() { Key = "total_citas", Label = "Visitas", Type = "number" },
                new() { Key = "ultima_visita", Label = "Última cita", Type = "date" }
            ],
            Rows = rows
        };
    }

    private async Task<VisualQueryResultDto> QueryPagosAsync(
        VisualQueryRequest req, int? vetId, DateTime? desdeUtc, DateTime? hastaUtc, string? texto, CancellationToken ct)
    {
        var where = new List<string>();
        var dp = new DynamicParameters();

        if (desdeUtc.HasValue) { where.Add("p.fecha_hora >= @Desde"); dp.Add("Desde", desdeUtc.Value); }
        if (hastaUtc.HasValue) { where.Add("p.fecha_hora < @Hasta"); dp.Add("Hasta", hastaUtc.Value); }
        if (vetId.HasValue) { where.Add("c.veterinario_id = @VetId"); dp.Add("VetId", vetId.Value); }
        if (!string.IsNullOrWhiteSpace(req.MetodoPago)) { where.Add("p.metodo_pago = @Metodo"); dp.Add("Metodo", req.MetodoPago.Trim()); }
        if (texto is not null)
        {
            where.Add("(m.nombre ILIKE @Txt OR d.nombre ILIKE @Txt OR d.apellido ILIKE @Txt OR u.email ILIKE @Txt)");
            dp.Add("Txt", $"%{texto}%");
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : string.Empty;
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var rowsRaw = (await conn.QueryAsync(
            $@"SELECT p.id,
                      p.fecha_hora,
                      p.cita_id,
                      m.nombre AS mascota,
                      TRIM(CONCAT(d.nombre, ' ', d.apellido)) AS dueno,
                      TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS veterinario,
                      p.metodo_pago,
                      p.monto_total,
                      u.email AS cajero
               FROM pagos p
               INNER JOIN citas c ON c.id = p.cita_id
               INNER JOIN mascotas m ON m.id = c.mascota_id
               INNER JOIN duenos d ON d.id = m.dueno_id
               INNER JOIN veterinarios v ON v.id = c.veterinario_id
               INNER JOIN usuarios u ON u.id = p.usuario_id
               {whereSql}
               ORDER BY p.fecha_hora DESC
               LIMIT 250;", dp)).ToList();

        decimal totalRecaudado = 0;
        var rows = rowsRaw.Select(r =>
        {
            totalRecaudado += (decimal)r.monto_total;
            return new Dictionary<string, object?>
            {
                ["id"] = r.id,
                ["fecha_hora"] = r.fecha_hora,
                ["cita_id"] = r.cita_id,
                ["mascota"] = r.mascota,
                ["dueno"] = r.dueno,
                ["veterinario"] = r.veterinario,
                ["metodo_pago"] = r.metodo_pago,
                ["monto_total"] = r.monto_total,
                ["cajero"] = r.cajero
            };
        }).ToList();

        return new VisualQueryResultDto
        {
            Dataset = "pagos",
            Engine = "PostgreSQL",
            Total = rows.Count,
            SummaryLabel = "Total recaudado",
            SummaryValue = totalRecaudado.ToString("C2", CultureInfo.GetCultureInfo("es-MX")),
            Columns =
            [
                new() { Key = "id", Label = "Pago", Type = "id" },
                new() { Key = "fecha_hora", Label = "Fecha", Type = "date" },
                new() { Key = "cita_id", Label = "Cita", Type = "id" },
                new() { Key = "mascota", Label = "Mascota", Type = "text" },
                new() { Key = "dueno", Label = "Dueño", Type = "text" },
                new() { Key = "veterinario", Label = "Veterinario", Type = "text" },
                new() { Key = "metodo_pago", Label = "Método", Type = "text" },
                new() { Key = "monto_total", Label = "Monto", Type = "currency" },
                new() { Key = "cajero", Label = "Registrado por", Type = "text" }
            ],
            Rows = rows
        };
    }

    private async Task<VisualQueryResultDto> QueryRecetasAsync(
        VisualQueryRequest req, int? vetId, DateTime? desdeUtc, DateTime? hastaUtc, string? texto, CancellationToken ct)
    {
        var where = new List<string>();
        var dp = new DynamicParameters();

        if (desdeUtc.HasValue) { where.Add("c.fecha_hora >= @Desde"); dp.Add("Desde", desdeUtc.Value); }
        if (hastaUtc.HasValue) { where.Add("c.fecha_hora < @Hasta"); dp.Add("Hasta", hastaUtc.Value); }
        if (vetId.HasValue) { where.Add("c.veterinario_id = @VetId"); dp.Add("VetId", vetId.Value); }
        if (req.MedicamentoId.HasValue) { where.Add("med.id = @MedId"); dp.Add("MedId", req.MedicamentoId.Value); }
        if (req.EspecieId.HasValue) { where.Add("e.id = @EspecieId"); dp.Add("EspecieId", req.EspecieId.Value); }
        if (texto is not null)
        {
            where.Add("(med.nombre ILIKE @Txt OR m.nombre ILIKE @Txt OR rec.dosis ILIKE @Txt OR d.nombre ILIKE @Txt OR d.apellido ILIKE @Txt)");
            dp.Add("Txt", $"%{texto}%");
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : string.Empty;
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var rowsRaw = (await conn.QueryAsync(
            $@"SELECT rec.id,
                      c.fecha_hora,
                      c.id AS cita_id,
                      m.nombre AS mascota,
                      e.nombre AS especie,
                      TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS veterinario,
                      med.nombre AS medicamento,
                      med.presentacion,
                      rec.dosis
               FROM recetas rec
               INNER JOIN citas c ON c.id = rec.cita_id
               INNER JOIN medicamentos med ON med.id = rec.medicamento_id
               INNER JOIN mascotas m ON m.id = c.mascota_id
               INNER JOIN razas r ON r.id = m.raza_id
               INNER JOIN especies e ON e.id = r.especie_id
               INNER JOIN veterinarios v ON v.id = c.veterinario_id
               {whereSql}
               ORDER BY c.fecha_hora DESC, rec.id DESC
               LIMIT 250;", dp)).ToList();

        var rows = rowsRaw.Select(r => new Dictionary<string, object?>
        {
            ["id"] = r.id,
            ["fecha_hora"] = r.fecha_hora,
            ["cita_id"] = r.cita_id,
            ["mascota"] = r.mascota,
            ["especie"] = r.especie,
            ["veterinario"] = r.veterinario,
            ["medicamento"] = r.medicamento,
            ["presentacion"] = r.presentacion,
            ["dosis"] = r.dosis
        }).ToList();

        return new VisualQueryResultDto
        {
            Dataset = "recetas",
            Engine = "PostgreSQL",
            Total = rows.Count,
            Columns =
            [
                new() { Key = "id", Label = "ID", Type = "id" },
                new() { Key = "fecha_hora", Label = "Fecha", Type = "date" },
                new() { Key = "cita_id", Label = "Cita", Type = "id" },
                new() { Key = "mascota", Label = "Mascota", Type = "text" },
                new() { Key = "especie", Label = "Especie", Type = "text" },
                new() { Key = "veterinario", Label = "Veterinario", Type = "text" },
                new() { Key = "medicamento", Label = "Medicamento", Type = "text" },
                new() { Key = "presentacion", Label = "Presentación", Type = "text" },
                new() { Key = "dosis", Label = "Dosis", Type = "text" }
            ],
            Rows = rows
        };
    }

    private async Task<VisualQueryResultDto> QueryServiciosAsync(
        VisualQueryRequest req, int? vetId, DateTime? desdeUtc, DateTime? hastaUtc, string? texto, CancellationToken ct)
    {
        var where = new List<string>();
        var dp = new DynamicParameters();

        if (desdeUtc.HasValue) { where.Add("c.fecha_hora >= @Desde"); dp.Add("Desde", desdeUtc.Value); }
        if (hastaUtc.HasValue) { where.Add("c.fecha_hora < @Hasta"); dp.Add("Hasta", hastaUtc.Value); }
        if (vetId.HasValue) { where.Add("c.veterinario_id = @VetId"); dp.Add("VetId", vetId.Value); }
        if (req.ServicioId.HasValue) { where.Add("s.id = @SrvId"); dp.Add("SrvId", req.ServicioId.Value); }
        if (req.EspecieId.HasValue) { where.Add("e.id = @EspecieId"); dp.Add("EspecieId", req.EspecieId.Value); }
        if (texto is not null)
        {
            where.Add("(s.nombre ILIKE @Txt OR m.nombre ILIKE @Txt OR d.nombre ILIKE @Txt OR d.apellido ILIKE @Txt)");
            dp.Add("Txt", $"%{texto}%");
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : string.Empty;
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var rowsRaw = (await conn.QueryAsync(
            $@"SELECT cs.id,
                      c.fecha_hora,
                      c.id AS cita_id,
                      m.nombre AS mascota,
                      TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS veterinario,
                      s.nombre AS servicio,
                      cs.cantidad,
                      s.precio_base,
                      (cs.cantidad * s.precio_base) AS subtotal
               FROM cita_servicio cs
               INNER JOIN citas c ON c.id = cs.cita_id
               INNER JOIN servicios s ON s.id = cs.servicio_id
               INNER JOIN mascotas m ON m.id = c.mascota_id
               INNER JOIN razas r ON r.id = m.raza_id
               INNER JOIN especies e ON e.id = r.especie_id
               INNER JOIN veterinarios v ON v.id = c.veterinario_id
               {whereSql}
               ORDER BY c.fecha_hora DESC, cs.id DESC
               LIMIT 250;", dp)).ToList();

        decimal totalImporte = 0;
        var rows = rowsRaw.Select(r =>
        {
            totalImporte += (decimal)r.subtotal;
            return new Dictionary<string, object?>
            {
                ["id"] = r.id,
                ["fecha_hora"] = r.fecha_hora,
                ["cita_id"] = r.cita_id,
                ["mascota"] = r.mascota,
                ["veterinario"] = r.veterinario,
                ["servicio"] = r.servicio,
                ["cantidad"] = r.cantidad,
                ["precio_base"] = r.precio_base,
                ["subtotal"] = r.subtotal
            };
        }).ToList();

        return new VisualQueryResultDto
        {
            Dataset = "servicios",
            Engine = "PostgreSQL",
            Total = rows.Count,
            SummaryLabel = "Importe total",
            SummaryValue = totalImporte.ToString("C2", CultureInfo.GetCultureInfo("es-MX")),
            Columns =
            [
                new() { Key = "id", Label = "ID", Type = "id" },
                new() { Key = "fecha_hora", Label = "Fecha", Type = "date" },
                new() { Key = "cita_id", Label = "Cita", Type = "id" },
                new() { Key = "mascota", Label = "Mascota", Type = "text" },
                new() { Key = "veterinario", Label = "Veterinario", Type = "text" },
                new() { Key = "servicio", Label = "Servicio", Type = "text" },
                new() { Key = "cantidad", Label = "Cant.", Type = "number" },
                new() { Key = "precio_base", Label = "Precio unit.", Type = "currency" },
                new() { Key = "subtotal", Label = "Subtotal", Type = "currency" }
            ],
            Rows = rows
        };
    }

    private async Task<VisualQueryResultDto> QueryExpedientesMongoAsync(
        VisualQueryRequest req, int? vetId, DateTime? desdeUtc, DateTime? hastaUtc, string? texto, CancellationToken ct)
    {
        var fb = Builders<ExpedienteClinicoDoc>.Filter;
        var filters = new List<FilterDefinition<ExpedienteClinicoDoc>>();

        if (desdeUtc.HasValue) filters.Add(fb.Gte(x => x.FechaConsulta, desdeUtc.Value));
        if (hastaUtc.HasValue) filters.Add(fb.Lt(x => x.FechaConsulta, hastaUtc.Value));
        if (vetId.HasValue) filters.Add(fb.Eq("veterinario.sql_id", vetId.Value));
        if (!string.IsNullOrWhiteSpace(req.Sexo)) filters.Add(fb.Eq("mascota.sexo", req.Sexo.Trim()));

        if (req.EspecieId.HasValue || req.RazaId.HasValue)
        {
            await using var conn = await _pg.OpenConnectionAsync(ct);
            if (req.EspecieId.HasValue)
            {
                var esp = await conn.ExecuteScalarAsync<string?>("SELECT nombre FROM especies WHERE id = @Id;", new { Id = req.EspecieId.Value });
                if (!string.IsNullOrWhiteSpace(esp)) filters.Add(fb.Eq("mascota.especie", esp));
            }
            if (req.RazaId.HasValue)
            {
                var raza = await conn.ExecuteScalarAsync<string?>("SELECT nombre FROM razas WHERE id = @Id;", new { Id = req.RazaId.Value });
                if (!string.IsNullOrWhiteSpace(raza)) filters.Add(fb.Eq("mascota.raza", raza));
            }
        }

        if (texto is not null)
        {
            var rx = new BsonRegularExpression(Regex.Escape(texto), "i");
            filters.Add(fb.Or(
                fb.Regex("mascota.nombre", rx),
                fb.Regex("dueno.nombre_completo", rx),
                fb.Regex("diagnostico", rx),
                fb.Regex("motivo_consulta", rx)));
        }

        var combined = filters.Count > 0 ? fb.And(filters) : fb.Empty;
        var docs = await _mongo.Expedientes
            .Find(combined)
            .SortByDescending(x => x.FechaConsulta)
            .Limit(250)
            .ToListAsync(ct);

        var rows = docs.Select(d => new Dictionary<string, object?>
        {
            ["cita_sql_id"] = d.CitaSqlId,
            ["fecha_consulta"] = d.FechaConsulta,
            ["mascota"] = d.Mascota.Nombre,
            ["especie_raza"] = $"{d.Mascota.Especie} · {d.Mascota.Raza}",
            ["dueno"] = d.Dueno.NombreCompleto,
            ["veterinario"] = d.Veterinario.NombreCompleto,
            ["diagnostico"] = d.Diagnostico,
            ["recetas_count"] = d.Recetas.Count,
            ["servicios_count"] = d.ServiciosAplicados.Count
        }).ToList();

        return new VisualQueryResultDto
        {
            Dataset = "expedientes",
            Engine = "MongoDB",
            Total = rows.Count,
            Columns =
            [
                new() { Key = "cita_sql_id", Label = "Cita SQL", Type = "id" },
                new() { Key = "fecha_consulta", Label = "Fecha consulta", Type = "date" },
                new() { Key = "mascota", Label = "Mascota", Type = "text" },
                new() { Key = "especie_raza", Label = "Especie y raza", Type = "text" },
                new() { Key = "dueno", Label = "Dueño", Type = "text" },
                new() { Key = "veterinario", Label = "Veterinario", Type = "text" },
                new() { Key = "diagnostico", Label = "Diagnóstico", Type = "text" },
                new() { Key = "recetas_count", Label = "Recetas", Type = "number" },
                new() { Key = "servicios_count", Label = "Servicios", Type = "number" }
            ],
            Rows = rows
        };
    }

    private static string FormatCsvValue(object? val, string type)
    {
        if (val is null) return string.Empty;
        if (val is DateTime dt) return dt.ToString("yyyy-MM-dd HH:mm");
        if (type == "currency" && decimal.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var dec))
        {
            return dec.ToString("F2", CultureInfo.InvariantCulture);
        }
        return Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string CsvEscape(string value)
    {
        var clean = value.Replace("\r", " ").Replace("\n", " ");
        // Anti "CSV injection": Excel ejecuta como fórmula lo que empieza con = + - @ (o tab).
        if (clean.Length > 0 && "=+-@\t".Contains(clean[0]) && !decimal.TryParse(clean, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            clean = "'" + clean;
        }
        return clean.Contains(',') || clean.Contains('"')
            ? $"\"{clean.Replace("\"", "\"\"")}\""
            : clean;
    }
}
