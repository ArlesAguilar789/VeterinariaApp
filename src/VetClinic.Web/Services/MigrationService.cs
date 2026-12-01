using Dapper;
using MongoDB.Driver;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class MigrationService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly AuditService _audit;

    public MigrationService(PostgresConnectionFactory pg, MongoContext mongo, AuditService audit)
    {
        _pg = pg;
        _mongo = mongo;
        _audit = audit;
    }

    public async Task<List<PendingMigrationDto>> GetPendingAsync(CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var rows = await conn.QueryAsync<PendingMigrationDto>(
            @"SELECT c.id AS CitaId,
                     c.fecha_hora,
                     m.nombre AS MascotaNombre,
                     CONCAT(e.nombre, ' · ', r.nombre) AS EspecieRaza,
                     TRIM(CONCAT(d.nombre, ' ', d.apellido)) AS DuenoNombre,
                     TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS VeterinarioNombre,
                     c.motivo,
                     c.diagnostico,
                     (SELECT COUNT(*) FROM recetas rec WHERE rec.cita_id = c.id) AS TotalRecetas,
                     (SELECT COUNT(*) FROM cita_servicio cs WHERE cs.cita_id = c.id) AS TotalServicios
              FROM citas c
              INNER JOIN mascotas m ON m.id = c.mascota_id
              INNER JOIN duenos d ON d.id = m.dueno_id
              INNER JOIN razas r ON r.id = m.raza_id
              INNER JOIN especies e ON e.id = r.especie_id
              INNER JOIN veterinarios v ON v.id = c.veterinario_id
              WHERE c.estado = 'Finalizada'
                AND c.migrado_nosql = FALSE
              ORDER BY c.fecha_hora ASC;");

        return rows.ToList();
    }

    public async Task<MigrationResultDto> MigrateCitaAsync(int citaId, UserSessionContext actor, CancellationToken ct = default)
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
                     c.migrado_nosql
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

        if (cita.Estado != "Finalizada")
        {
            throw new InvalidOperationException("Solo pueden migrarse citas con estado Finalizada.");
        }

        if (cita.MigradoNosql)
        {
            throw new InvalidOperationException("Esta cita ya fue migrada previamente a MongoDB.");
        }

        var recetas = (await conn.QueryAsync<RecetaMongo>(
            @"SELECT med.nombre AS Medicamento, med.presentacion, rec.dosis
              FROM recetas rec
              INNER JOIN medicamentos med ON med.id = rec.medicamento_id
              WHERE rec.cita_id = @CitaId;",
            new { CitaId = citaId })).ToList();

        var servicios = (await conn.QueryAsync<ServicioMongo>(
            @"SELECT s.nombre, cs.cantidad, s.precio_base
              FROM cita_servicio cs
              INNER JOIN servicios s ON s.id = cs.servicio_id
              WHERE cs.cita_id = @CitaId;",
            new { CitaId = citaId })).ToList();

        var existingDoc = await _mongo.Expedientes
            .Find(x => x.CitaSqlId == citaId)
            .FirstOrDefaultAsync(ct);

        string mongoId;
        if (existingDoc is null)
        {
            var doc = new ExpedienteClinicoDoc
            {
                CitaSqlId = cita.Id,
                FechaConsulta = cita.FechaHora.ToUniversalTime(),
                FechaMigracion = DateTime.UtcNow,
                Mascota = new MascotaMongo
                {
                    SqlId = cita.MascotaId,
                    Nombre = cita.MascotaNombre,
                    Especie = cita.Especie,
                    Raza = cita.Raza,
                    Sexo = cita.MascotaSexo
                },
                Dueno = new DuenoMongo
                {
                    SqlId = cita.DuenoId,
                    NombreCompleto = cita.DuenoNombre,
                    Telefono = cita.DuenoTelefono
                },
                Veterinario = new VeterinarioMongo
                {
                    SqlId = cita.VeterinarioId,
                    NombreCompleto = cita.VeterinarioNombre,
                    Cedula = cita.VeterinarioCedula
                },
                MotivoConsulta = cita.Motivo,
                Diagnostico = cita.Diagnostico ?? string.Empty,
                NotasClinicas = cita.NotasClinicas ?? string.Empty,
                Recetas = recetas,
                ServiciosAplicados = servicios
            };

            await _mongo.Expedientes.InsertOneAsync(doc, cancellationToken: ct);
            mongoId = doc.Id ?? string.Empty;
        }
        else
        {
            mongoId = existingDoc.Id ?? string.Empty;
        }

        await conn.ExecuteAsync(
            "UPDATE citas SET migrado_nosql = TRUE WHERE id = @CitaId;",
            new { CitaId = citaId });

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "MongoDB",
            "MIGRACION",
            $"Cita SQL #{citaId} migrada a expedientes_clinicos (Mongo ID: {mongoId}).",
            ct);

        return new MigrationResultDto
        {
            CitaId = citaId,
            MongoDocumentId = mongoId,
            Mensaje = $"Cita #{citaId} migrada correctamente a MongoDB Atlas."
        };
    }
}
