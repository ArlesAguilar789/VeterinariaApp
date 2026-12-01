using Dapper;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class ReceptionService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly AuditService _audit;

    public ReceptionService(PostgresConnectionFactory pg, AuditService audit)
    {
        _pg = pg;
        _audit = audit;
    }

    public async Task<object> GetCatalogsAsync(CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var especies = (await conn.QueryAsync<EspecieDto>(
            "SELECT id, nombre FROM especies ORDER BY nombre;")).ToList();

        var razas = (await conn.QueryAsync<RazaDto>(
            @"SELECT r.id, r.especie_id, e.nombre AS EspecieNombre, r.nombre
              FROM razas r
              INNER JOIN especies e ON e.id = r.especie_id
              ORDER BY e.nombre, r.nombre;")).ToList();

        var veterinarios = (await conn.QueryAsync<VeterinarioDto>(
            "SELECT id, nombre, apellido, cedula FROM veterinarios ORDER BY nombre, apellido;")).ToList();

        var duenos = (await conn.QueryAsync<DuenoDto>(
            "SELECT id, nombre, apellido, telefono, email FROM duenos ORDER BY id DESC;")).ToList();

        var mascotas = (await conn.QueryAsync<MascotaDto>(
            @"SELECT m.id, m.dueno_id,
                     TRIM(CONCAT(d.nombre, ' ', d.apellido)) AS DuenoNombre,
                     d.telefono AS DuenoTelefono,
                     m.raza_id,
                     e.nombre AS EspecieNombre,
                     r.nombre AS RazaNombre,
                     m.nombre, m.fecha_nacimiento, m.sexo
              FROM mascotas m
              INNER JOIN duenos d ON d.id = m.dueno_id
              INNER JOIN razas r ON r.id = m.raza_id
              INNER JOIN especies e ON e.id = r.especie_id
              ORDER BY m.id DESC;")).ToList();

        var servicios = (await conn.QueryAsync<ServicioDto>(
            "SELECT id, nombre, precio_base FROM servicios ORDER BY nombre;")).ToList();

        var medicamentos = (await conn.QueryAsync<MedicamentoDto>(
            "SELECT id, nombre, presentacion, stock FROM medicamentos ORDER BY nombre;")).ToList();

        return new
        {
            especies,
            razas,
            veterinarios,
            duenos,
            mascotas,
            servicios,
            medicamentos
        };
    }

    public async Task<List<CitaAgendaDto>> GetAgendaAsync(DateTime? fecha, int? veterinarioId, bool todas = false, CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);

        var targetDate = (fecha ?? DateTime.Today).Date;
        var startUtc = DateTime.SpecifyKind(targetDate, DateTimeKind.Local).ToUniversalTime();
        var endUtc = DateTime.SpecifyKind(targetDate.AddDays(1), DateTimeKind.Local).ToUniversalTime();

        var where = new List<string>();
        var dp = new DynamicParameters();

        if (!todas)
        {
            where.Add("c.fecha_hora >= @StartUtc AND c.fecha_hora < @EndUtc");
            dp.Add("StartUtc", startUtc);
            dp.Add("EndUtc", endUtc);
        }

        if (veterinarioId.HasValue)
        {
            where.Add("c.veterinario_id = @VetId");
            dp.Add("VetId", veterinarioId.Value);
        }

        var whereSql = where.Count > 0 ? $"WHERE {string.Join(" AND ", where)}" : string.Empty;

        var sql = $@"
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
            {whereSql}
            ORDER BY c.fecha_hora ASC;";

        var rows = await conn.QueryAsync<CitaAgendaDto>(sql, dp);

        return rows.ToList();
    }

    public async Task<DuenoDto> CreateDuenoAsync(CreateDuenoRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre) || string.IsNullOrWhiteSpace(req.Apellido) || string.IsNullOrWhiteSpace(req.Telefono))
        {
            throw new ArgumentException("Nombre, apellido y teléfono del dueño son obligatorios.");
        }

        var email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim().ToLowerInvariant();

        await using var conn = await _pg.OpenConnectionAsync(ct);

        if (email is not null)
        {
            var exists = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM duenos WHERE LOWER(email) = @Email;",
                new { Email = email });
            if (exists > 0)
            {
                throw new InvalidOperationException("Ya existe un dueño registrado con ese correo electrónico.");
            }
        }

        var id = await conn.ExecuteScalarAsync<int>(
            @"INSERT INTO duenos (nombre, apellido, telefono, email)
              VALUES (@Nombre, @Apellido, @Telefono, @Email)
              RETURNING id;",
            new
            {
                Nombre = req.Nombre.Trim(),
                Apellido = req.Apellido.Trim(),
                Telefono = req.Telefono.Trim(),
                Email = email
            });

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "INSERT",
            $"Alta de dueño #{id}: {req.Nombre.Trim()} {req.Apellido.Trim()}.",
            ct);

        return await conn.QueryFirstAsync<DuenoDto>(
            "SELECT id, nombre, apellido, telefono, email FROM duenos WHERE id = @Id;",
            new { Id = id });
    }

    public async Task<MascotaDto> CreateMascotaAsync(CreateMascotaRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (req.DuenoId <= 0 || req.RazaId <= 0 || string.IsNullOrWhiteSpace(req.Nombre))
        {
            throw new ArgumentException("Dueño, raza y nombre de la mascota son obligatorios.");
        }

        if (req.Sexo is not ("Macho" or "Hembra"))
        {
            throw new ArgumentException("El sexo debe ser Macho o Hembra.");
        }

        await using var conn = await _pg.OpenConnectionAsync(ct);

        var id = await conn.ExecuteScalarAsync<int>(
            @"INSERT INTO mascotas (dueno_id, raza_id, nombre, fecha_nacimiento, sexo)
              VALUES (@DuenoId, @RazaId, @Nombre, @FechaNacimiento, @Sexo)
              RETURNING id;",
            new
            {
                req.DuenoId,
                req.RazaId,
                Nombre = req.Nombre.Trim(),
                FechaNacimiento = req.FechaNacimiento?.Date,
                req.Sexo
            });

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "INSERT",
            $"Alta de mascota #{id}: {req.Nombre.Trim()} (Dueño #{req.DuenoId}).",
            ct);

        return await conn.QueryFirstAsync<MascotaDto>(
            @"SELECT m.id, m.dueno_id,
                     TRIM(CONCAT(d.nombre, ' ', d.apellido)) AS DuenoNombre,
                     d.telefono AS DuenoTelefono,
                     m.raza_id,
                     e.nombre AS EspecieNombre,
                     r.nombre AS RazaNombre,
                     m.nombre, m.fecha_nacimiento, m.sexo
              FROM mascotas m
              INNER JOIN duenos d ON d.id = m.dueno_id
              INNER JOIN razas r ON r.id = m.raza_id
              INNER JOIN especies e ON e.id = r.especie_id
              WHERE m.id = @Id;",
            new { Id = id });
    }

    public async Task<CitaAgendaDto> CreateCitaAsync(CreateCitaRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (req.MascotaId <= 0 || req.VeterinarioId <= 0 || string.IsNullOrWhiteSpace(req.Motivo))
        {
            throw new ArgumentException("Mascota, veterinario y motivo de consulta son obligatorios.");
        }

        var fechaUtc = req.FechaHora.Kind switch
        {
            DateTimeKind.Utc => req.FechaHora,
            DateTimeKind.Local => req.FechaHora.ToUniversalTime(),
            _ => DateTime.SpecifyKind(req.FechaHora, DateTimeKind.Local).ToUniversalTime()
        };

        await using var conn = await _pg.OpenConnectionAsync(ct);

        // Validación anti-empalme de horario (+/- 30 minutos para el mismo veterinario en citas activas)
        var overlapCount = await conn.ExecuteScalarAsync<int>(
            @"SELECT COUNT(*)
              FROM citas
              WHERE veterinario_id = @VetId
                AND estado <> 'Cancelada'
                AND ABS(EXTRACT(EPOCH FROM (fecha_hora - @FechaUtc))) < 1800;",
            new { VetId = req.VeterinarioId, FechaUtc = fechaUtc });

        if (overlapCount > 0)
        {
            throw new InvalidOperationException(
                "Empalme de horario detectado: el veterinario ya tiene una cita programada en un rango de 30 minutos.");
        }

        var id = await conn.ExecuteScalarAsync<int>(
            @"INSERT INTO citas (mascota_id, veterinario_id, fecha_hora, motivo, estado, migrado_nosql)
              VALUES (@MascotaId, @VeterinarioId, @FechaUtc, @Motivo, 'En espera', FALSE)
              RETURNING id;",
            new
            {
                req.MascotaId,
                req.VeterinarioId,
                FechaUtc = fechaUtc,
                Motivo = req.Motivo.Trim()
            });

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "INSERT",
            $"Nueva cita #{id} programada para mascota #{req.MascotaId} con veterinario #{req.VeterinarioId}.",
            ct);

        var items = await GetAgendaAsync(null, null, true, ct);
        return items.First(x => x.Id == id);
    }

    public async Task UpdateCitaEstadoAsync(int citaId, string nuevoEstado, UserSessionContext actor, CancellationToken ct = default)
    {
        if (nuevoEstado is not ("En espera" or "En consulta" or "Cancelada"))
        {
            throw new ArgumentException("Desde recepción solo se permite cambiar a: En espera, En consulta o Cancelada.");
        }

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var currentEstado = await conn.ExecuteScalarAsync<string?>(
            "SELECT estado FROM citas WHERE id = @Id;",
            new { Id = citaId });

        if (currentEstado is null)
        {
            throw new KeyNotFoundException("Cita no encontrada.");
        }

        if (currentEstado == "Finalizada")
        {
            throw new InvalidOperationException("No se puede modificar el estado de una cita que ya fue finalizada.");
        }

        await conn.ExecuteAsync(
            "UPDATE citas SET estado = @Estado WHERE id = @Id;",
            new { Id = citaId, Estado = nuevoEstado });

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "UPDATE",
            $"Cita #{citaId} cambió de estado '{currentEstado}' a '{nuevoEstado}'.",
            ct);
    }

    public async Task<PagoDto> RegistrarPagoAsync(PagoRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (req.CitaId <= 0 || req.MontoTotal <= 0)
        {
            throw new ArgumentException("Debe seleccionar una cita y un monto mayor a cero.");
        }

        if (req.MetodoPago is not ("Efectivo" or "Tarjeta" or "Transferencia"))
        {
            throw new ArgumentException("Método de pago inválido. Use Efectivo, Tarjeta o Transferencia.");
        }

        await using var conn = await _pg.OpenConnectionAsync(ct);

        var citaEstado = await conn.ExecuteScalarAsync<string?>(
            "SELECT estado FROM citas WHERE id = @Id;",
            new { Id = req.CitaId });

        if (citaEstado is null)
        {
            throw new KeyNotFoundException("La cita indicada no existe.");
        }

        if (citaEstado == "Cancelada")
        {
            throw new InvalidOperationException("No se puede registrar un pago para una cita cancelada.");
        }

        var pagoId = await conn.ExecuteScalarAsync<int>(
            @"INSERT INTO pagos (cita_id, usuario_id, monto_total, metodo_pago, fecha_hora)
              VALUES (@CitaId, @UserId, @MontoTotal, @MetodoPago, NOW())
              RETURNING id;",
            new
            {
                req.CitaId,
                UserId = actor.UserId,
                req.MontoTotal,
                req.MetodoPago
            });

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "INSERT",
            $"Pago #{pagoId} registrado para cita #{req.CitaId} por ${req.MontoTotal:F2} ({req.MetodoPago}).",
            ct);

        return await conn.QueryFirstAsync<PagoDto>(
            @"SELECT p.id, p.cita_id, p.usuario_id, u.email AS UsuarioEmail, p.monto_total, p.metodo_pago, p.fecha_hora
              FROM pagos p
              INNER JOIN usuarios u ON u.id = p.usuario_id
              WHERE p.id = @Id;",
            new { Id = pagoId });
    }

    public async Task<List<PagoDto>> GetPagosRecientesAsync(CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<PagoDto>(
            @"SELECT p.id, p.cita_id, p.usuario_id, u.email AS UsuarioEmail, p.monto_total, p.metodo_pago, p.fecha_hora
              FROM pagos p
              INNER JOIN usuarios u ON u.id = p.usuario_id
              ORDER BY p.fecha_hora DESC
              LIMIT 25;");
        return rows.ToList();
    }
}
