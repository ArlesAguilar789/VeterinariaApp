using Dapper;
using MongoDB.Driver;
using VetClinic.Web.Data;
using VetClinic.Web.Middleware;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class DoctorService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly AuditService _audit;

    public DoctorService(PostgresConnectionFactory pg, MongoContext mongo, AuditService audit)
    {
        _pg = pg;
        _mongo = mongo;
        _audit = audit;
    }

    public async Task<List<CitaAgendaDto>> GetDoctorQueueAsync(int veterinarioId, bool incluirFinalizadas = true, CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var sql = @"
            SELECT c.id,
                   c.mascota_id,
                   m.nombre AS MascotaNombre,
                   e.nombre AS Especie,
                   r.nombre AS Raza,
                   m.sexo AS MascotaSexo,
                   d.id AS DuenoId,
                   TRIM(CONCAT(d.nombre, ' ', d.apellido)) AS DuenoNombre,
                   d.telefono AS DuenoTelefono,
                   c.veterinario_id,
                   TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS VeterinarioNombre,
                   v.cedula AS VeterinarioCedula,
                   c.fecha_hora,
                   c.motivo,
                   c.estado,
                   c.diagnostico,
                   c.notas_clinicas,
                   c.migrado_nosql,
                   COALESCE((SELECT SUM(cs.cantidad * s.precio_base)
                             FROM cita_servicio cs
                             INNER JOIN servicios s ON s.id = cs.servicio_id
                             WHERE cs.cita_id = c.id), 0) AS TotalServicios,
                   COALESCE((SELECT SUM(p.monto_total)
                             FROM pagos p
                             WHERE p.cita_id = c.id), 0) AS TotalPagado
            FROM citas c
            INNER JOIN mascotas m ON m.id = c.mascota_id
            INNER JOIN duenos d ON d.id = m.dueno_id
            INNER JOIN razas r ON r.id = m.raza_id
            INNER JOIN especies e ON e.id = r.especie_id
            INNER JOIN veterinarios v ON v.id = c.veterinario_id
            WHERE c.veterinario_id = @VetId
              AND c.estado <> 'Cancelada'
              AND (@IncluirFin = TRUE OR c.estado <> 'Finalizada')
            ORDER BY CASE c.estado
                         WHEN 'En consulta' THEN 1
                         WHEN 'En espera' THEN 2
                         WHEN 'Finalizada' THEN 3
                         ELSE 4
                     END,
                     c.fecha_hora ASC;";

        var rows = await conn.QueryAsync<CitaAgendaDto>(
            sql,
            new { VetId = veterinarioId, IncluirFin = incluirFinalizadas });

        return rows.ToList();
    }

    public async Task<DoctorCitaDetalleDto> GetCitaDetalleAsync(int citaId, int veterinarioId, CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var cita = await conn.QueryFirstOrDefaultAsync<CitaAgendaDto>(
            @"SELECT c.id,
                     c.mascota_id,
                     m.nombre AS MascotaNombre,
                     e.nombre AS Especie,
                     r.nombre AS Raza,
                     m.sexo AS MascotaSexo,
                     d.id AS DuenoId,
                     TRIM(CONCAT(d.nombre, ' ', d.apellido)) AS DuenoNombre,
                     d.telefono AS DuenoTelefono,
                     c.veterinario_id,
                     TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS VeterinarioNombre,
                     v.cedula AS VeterinarioCedula,
                     c.fecha_hora,
                     c.motivo,
                     c.estado,
                     c.diagnostico,
                     c.notas_clinicas,
                     c.migrado_nosql,
                     COALESCE((SELECT SUM(cs.cantidad * s.precio_base)
                               FROM cita_servicio cs
                               INNER JOIN servicios s ON s.id = cs.servicio_id
                               WHERE cs.cita_id = c.id), 0) AS TotalServicios,
                     COALESCE((SELECT SUM(p.monto_total)
                               FROM pagos p
                               WHERE p.cita_id = c.id), 0) AS TotalPagado
              FROM citas c
              INNER JOIN mascotas m ON m.id = c.mascota_id
              INNER JOIN duenos d ON d.id = m.dueno_id
              INNER JOIN razas r ON r.id = m.raza_id
              INNER JOIN especies e ON e.id = r.especie_id
              INNER JOIN veterinarios v ON v.id = c.veterinario_id
              WHERE c.id = @CitaId;",
            new { CitaId = citaId });

        if (cita is null)
        {
            throw new KeyNotFoundException("Cita no encontrada.");
        }

        if (cita.VeterinarioId != veterinarioId)
        {
            throw new ForbiddenAccessException("Esta cita pertenece a otro veterinario.");
        }

        var recetas = (await conn.QueryAsync<RecetaDetalleDto>(
            @"SELECT rec.id, rec.medicamento_id, med.nombre AS Medicamento, med.presentacion, rec.dosis
              FROM recetas rec
              INNER JOIN medicamentos med ON med.id = rec.medicamento_id
              WHERE rec.cita_id = @CitaId
              ORDER BY rec.id ASC;",
            new { CitaId = citaId })).ToList();

        var servicios = (await conn.QueryAsync<CitaServicioDetalleDto>(
            @"SELECT cs.id, cs.servicio_id, s.nombre, cs.cantidad, s.precio_base
              FROM cita_servicio cs
              INNER JOIN servicios s ON s.id = cs.servicio_id
              WHERE cs.cita_id = @CitaId
              ORDER BY cs.id ASC;",
            new { CitaId = citaId })).ToList();

        var historialMongo = new List<ExpedienteClinicoDoc>();
        var mongoDisponible = false;
        if (!_mongo.IsRecentlyDown)
        {
            try
            {
                historialMongo = await _mongo.Expedientes
                    .Find(Builders<ExpedienteClinicoDoc>.Filter.Eq("mascota.sql_id", cita.MascotaId))
                    .SortByDescending(x => x.FechaConsulta)
                    .ToListAsync(ct);
                _mongo.MarkHealthy();
                mongoDisponible = true;
            }
            catch (Exception ex) when (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
                mongoDisponible = false;
            }
        }

        return new DoctorCitaDetalleDto
        {
            Cita = cita,
            Recetas = recetas,
            Servicios = servicios,
            HistorialMongo = historialMongo,
            MongoDisponible = mongoDisponible
        };
    }

    public async Task FinalizarCitaAsync(
        int citaId,
        int veterinarioId,
        FinalizarCitaRequest req,
        UserSessionContext actor,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Diagnostico))
        {
            throw new ArgumentException("El diagnóstico clínico es obligatorio para finalizar la consulta.");
        }

        await using var conn = await _pg.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            var citaInfo = await conn.QueryFirstOrDefaultAsync<(int VeterinarioId, string Estado, bool MigradoNosql)>(
                "SELECT veterinario_id, estado, migrado_nosql FROM citas WHERE id = @CitaId FOR UPDATE;",
                new { CitaId = citaId }, tx);

            if (citaInfo == default)
            {
                throw new KeyNotFoundException("Cita no encontrada.");
            }

            if (citaInfo.VeterinarioId != veterinarioId)
            {
                throw new ForbiddenAccessException("No tiene autorización para atender esta cita.");
            }

            if (citaInfo.Estado == "Cancelada")
            {
                throw new InvalidOperationException("No se puede finalizar una cita cancelada.");
            }

            if (citaInfo.MigradoNosql)
            {
                throw new InvalidOperationException("Esta cita ya fue migrada al expediente histórico en MongoDB.");
            }

            await conn.ExecuteAsync(
                @"UPDATE citas
                  SET diagnostico = @Diagnostico,
                      notas_clinicas = @NotasClinicas,
                      estado = 'Finalizada'
                  WHERE id = @CitaId;",
                new
                {
                    CitaId = citaId,
                    Diagnostico = req.Diagnostico.Trim(),
                    NotasClinicas = req.NotasClinicas?.Trim() ?? string.Empty
                }, tx);

            await conn.ExecuteAsync("DELETE FROM recetas WHERE cita_id = @CitaId;", new { CitaId = citaId }, tx);
            foreach (var receta in req.Recetas.Where(r => r.MedicamentoId > 0 && !string.IsNullOrWhiteSpace(r.Dosis)))
            {
                await conn.ExecuteAsync(
                    "INSERT INTO recetas (cita_id, medicamento_id, dosis) VALUES (@CitaId, @MedId, @Dosis);",
                    new { CitaId = citaId, MedId = receta.MedicamentoId, Dosis = receta.Dosis.Trim() }, tx);
            }

            await conn.ExecuteAsync("DELETE FROM cita_servicio WHERE cita_id = @CitaId;", new { CitaId = citaId }, tx);
            foreach (var srv in req.Servicios.Where(s => s.ServicioId > 0 && s.Cantidad > 0))
            {
                await conn.ExecuteAsync(
                    "INSERT INTO cita_servicio (cita_id, servicio_id, cantidad) VALUES (@CitaId, @SrvId, @Cantidad);",
                    new { CitaId = citaId, SrvId = srv.ServicioId, srv.Cantidad }, tx);
            }

            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "UPDATE",
            $"Consulta de cita #{citaId} finalizada por médico veterinario (Diagnóstico, {req.Recetas.Count} recetas, {req.Servicios.Count} servicios).",
            ct);
    }
}
