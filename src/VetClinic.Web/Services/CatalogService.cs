using Dapper;
using MongoDB.Driver;
using Npgsql;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class CatalogService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly AuditService _audit;

    public CatalogService(PostgresConnectionFactory pg, MongoContext mongo, AuditService audit)
    {
        _pg = pg;
        _mongo = mongo;
        _audit = audit;
    }

    public async Task<AdminCatalogSnapshotDto> GetSnapshotAsync(CancellationToken ct = default)
    {
        var snapshot = new AdminCatalogSnapshotDto
        {
            PostgresAvailable = false,
            MongoAvailable = false
        };

        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);

                snapshot.Medicamentos = (await conn.QueryAsync<MedicamentoDto>(
                    "SELECT id, nombre, presentacion, stock FROM medicamentos ORDER BY id ASC;")).ToList();

                snapshot.Servicios = (await conn.QueryAsync<ServicioDto>(
                    "SELECT id, nombre, precio_base FROM servicios ORDER BY id ASC;")).ToList();

                snapshot.Veterinarios = (await conn.QueryAsync<VeterinarioDto>(
                    "SELECT id, nombre, apellido, cedula FROM veterinarios ORDER BY id ASC;")).ToList();

                snapshot.Especies = (await conn.QueryAsync<EspecieDto>(
                    "SELECT id, nombre FROM especies ORDER BY nombre ASC;")).ToList();

                snapshot.Razas = (await conn.QueryAsync<RazaDto>(
                    @"SELECT r.id, r.especie_id, e.nombre AS EspecieNombre, r.nombre
                      FROM razas r
                      INNER JOIN especies e ON e.id = r.especie_id
                      ORDER BY e.nombre, r.nombre;")).ToList();

                snapshot.Mascotas = (await conn.QueryAsync<MascotaDto>(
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

                _pg.MarkHealthy();
                snapshot.PostgresAvailable = true;
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                _pg.MarkDown();
                snapshot.PostgresAvailable = false;
            }
        }

        if (!_mongo.IsRecentlyDown)
        {
            try
            {
                snapshot.Expedientes = await _mongo.Expedientes
                    .Find(FilterDefinition<ExpedienteClinicoDoc>.Empty)
                    .SortByDescending(x => x.FechaConsulta)
                    .Limit(200)
                    .ToListAsync(ct);

                _mongo.MarkHealthy();
                snapshot.MongoAvailable = true;
            }
            catch (Exception ex) when (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
                snapshot.MongoAvailable = false;
            }
        }

        return snapshot;
    }

    // ==========================================
    // MEDICAMENTOS
    // ==========================================
    public async Task<MedicamentoDto> CreateMedicamentoAsync(MedicamentoRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre) || string.IsNullOrWhiteSpace(req.Presentacion))
            throw new ArgumentException("Nombre y presentación del medicamento son obligatorios.");
        if (req.Stock < 0)
            throw new ArgumentException("El stock no puede ser negativo.");

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var id = await conn.ExecuteScalarAsync<int>(
            @"INSERT INTO medicamentos (nombre, presentacion, stock)
              VALUES (@Nombre, @Presentacion, @Stock)
              RETURNING id;",
            new { Nombre = req.Nombre.Trim(), Presentacion = req.Presentacion.Trim(), req.Stock });

        await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "INSERT",
            $"Alta de medicamento #{id}: {req.Nombre.Trim()} ({req.Presentacion.Trim()}, stock {req.Stock}).", ct);

        return await conn.QueryFirstAsync<MedicamentoDto>(
            "SELECT id, nombre, presentacion, stock FROM medicamentos WHERE id = @Id;", new { Id = id });
    }

    public async Task<MedicamentoDto> UpdateMedicamentoAsync(int id, MedicamentoRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre) || string.IsNullOrWhiteSpace(req.Presentacion))
            throw new ArgumentException("Nombre y presentación del medicamento son obligatorios.");
        if (req.Stock < 0)
            throw new ArgumentException("El stock no puede ser negativo.");

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var affected = await conn.ExecuteAsync(
            @"UPDATE medicamentos SET nombre = @Nombre, presentacion = @Presentacion, stock = @Stock WHERE id = @Id;",
            new { Id = id, Nombre = req.Nombre.Trim(), Presentacion = req.Presentacion.Trim(), req.Stock });

        if (affected == 0) throw new KeyNotFoundException("Medicamento no encontrado.");

        await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "UPDATE",
            $"Actualización de medicamento #{id}: {req.Nombre.Trim()} (stock {req.Stock}).", ct);

        return await conn.QueryFirstAsync<MedicamentoDto>(
            "SELECT id, nombre, presentacion, stock FROM medicamentos WHERE id = @Id;", new { Id = id });
    }

    public async Task DeleteMedicamentoAsync(int id, UserSessionContext actor, CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);
        try
        {
            var nombre = await conn.ExecuteScalarAsync<string?>("SELECT nombre FROM medicamentos WHERE id = @Id;", new { Id = id });
            if (nombre is null) throw new KeyNotFoundException("Medicamento no encontrado.");

            await conn.ExecuteAsync("DELETE FROM medicamentos WHERE id = @Id;", new { Id = id });
            await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "UPDATE",
                $"Eliminación de medicamento #{id}: {nombre}.", ct);
        }
        catch (PostgresException ex) when (ex.SqlState == "23503")
        {
            throw new InvalidOperationException("No se puede eliminar este medicamento porque ya está vinculado a recetas médicas.");
        }
    }

    // ==========================================
    // SERVICIOS
    // ==========================================
    public async Task<ServicioDto> CreateServicioAsync(ServicioRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre))
            throw new ArgumentException("El nombre del servicio es obligatorio.");
        if (req.PrecioBase < 0)
            throw new ArgumentException("El precio base no puede ser negativo.");

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var id = await conn.ExecuteScalarAsync<int>(
            @"INSERT INTO servicios (nombre, precio_base)
              VALUES (@Nombre, @PrecioBase)
              RETURNING id;",
            new { Nombre = req.Nombre.Trim(), req.PrecioBase });

        await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "INSERT",
            $"Alta de servicio #{id}: {req.Nombre.Trim()} (${req.PrecioBase:F2}).", ct);

        return await conn.QueryFirstAsync<ServicioDto>(
            "SELECT id, nombre, precio_base FROM servicios WHERE id = @Id;", new { Id = id });
    }

    public async Task<ServicioDto> UpdateServicioAsync(int id, ServicioRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre))
            throw new ArgumentException("El nombre del servicio es obligatorio.");
        if (req.PrecioBase < 0)
            throw new ArgumentException("El precio base no puede ser negativo.");

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var affected = await conn.ExecuteAsync(
            "UPDATE servicios SET nombre = @Nombre, precio_base = @PrecioBase WHERE id = @Id;",
            new { Id = id, Nombre = req.Nombre.Trim(), req.PrecioBase });

        if (affected == 0) throw new KeyNotFoundException("Servicio no encontrado.");

        await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "UPDATE",
            $"Actualización de servicio #{id}: {req.Nombre.Trim()} (${req.PrecioBase:F2}).", ct);

        return await conn.QueryFirstAsync<ServicioDto>(
            "SELECT id, nombre, precio_base FROM servicios WHERE id = @Id;", new { Id = id });
    }

    public async Task DeleteServicioAsync(int id, UserSessionContext actor, CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);
        try
        {
            var nombre = await conn.ExecuteScalarAsync<string?>("SELECT nombre FROM servicios WHERE id = @Id;", new { Id = id });
            if (nombre is null) throw new KeyNotFoundException("Servicio no encontrado.");

            await conn.ExecuteAsync("DELETE FROM servicios WHERE id = @Id;", new { Id = id });
            await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "UPDATE",
                $"Eliminación de servicio #{id}: {nombre}.", ct);
        }
        catch (PostgresException ex) when (ex.SqlState == "23503")
        {
            throw new InvalidOperationException("No se puede eliminar este servicio porque ya está registrado en citas.");
        }
    }

    // ==========================================
    // VETERINARIOS
    // ==========================================
    public async Task<VeterinarioDto> CreateVeterinarioAsync(VeterinarioRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre) || string.IsNullOrWhiteSpace(req.Apellido) || string.IsNullOrWhiteSpace(req.Cedula))
            throw new ArgumentException("Nombre, apellido y cédula son obligatorios.");

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var id = await conn.ExecuteScalarAsync<int>(
            @"INSERT INTO veterinarios (nombre, apellido, cedula)
              VALUES (@Nombre, @Apellido, @Cedula)
              RETURNING id;",
            new { Nombre = req.Nombre.Trim(), Apellido = req.Apellido.Trim(), Cedula = req.Cedula.Trim() });

        await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "INSERT",
            $"Alta de veterinario #{id}: {req.Nombre.Trim()} {req.Apellido.Trim()} ({req.Cedula.Trim()}).", ct);

        return await conn.QueryFirstAsync<VeterinarioDto>(
            "SELECT id, nombre, apellido, cedula FROM veterinarios WHERE id = @Id;", new { Id = id });
    }

    public async Task<VeterinarioDto> UpdateVeterinarioAsync(int id, VeterinarioRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre) || string.IsNullOrWhiteSpace(req.Apellido) || string.IsNullOrWhiteSpace(req.Cedula))
            throw new ArgumentException("Nombre, apellido y cédula son obligatorios.");

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var affected = await conn.ExecuteAsync(
            "UPDATE veterinarios SET nombre = @Nombre, apellido = @Apellido, cedula = @Cedula WHERE id = @Id;",
            new { Id = id, Nombre = req.Nombre.Trim(), Apellido = req.Apellido.Trim(), Cedula = req.Cedula.Trim() });

        if (affected == 0) throw new KeyNotFoundException("Veterinario no encontrado.");

        await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "UPDATE",
            $"Actualización de veterinario #{id}: {req.Nombre.Trim()} {req.Apellido.Trim()} ({req.Cedula.Trim()}).", ct);

        return await conn.QueryFirstAsync<VeterinarioDto>(
            "SELECT id, nombre, apellido, cedula FROM veterinarios WHERE id = @Id;", new { Id = id });
    }

    public async Task DeleteVeterinarioAsync(int id, UserSessionContext actor, CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);
        try
        {
            var cedula = await conn.ExecuteScalarAsync<string?>("SELECT cedula FROM veterinarios WHERE id = @Id;", new { Id = id });
            if (cedula is null) throw new KeyNotFoundException("Veterinario no encontrado.");

            await conn.ExecuteAsync("DELETE FROM veterinarios WHERE id = @Id;", new { Id = id });
            await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "UPDATE",
                $"Eliminación de veterinario #{id} ({cedula}).", ct);
        }
        catch (PostgresException ex) when (ex.SqlState == "23503")
        {
            throw new InvalidOperationException("No se puede eliminar este veterinario porque tiene citas o usuarios vinculados.");
        }
    }

    // ==========================================
    // ESPECIES Y RAZAS
    // ==========================================
    public async Task<EspecieDto> CreateEspecieAsync(EspecieRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Nombre))
            throw new ArgumentException("El nombre de la especie es obligatorio.");

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var id = await conn.ExecuteScalarAsync<int>(
            "INSERT INTO especies (nombre) VALUES (@Nombre) RETURNING id;",
            new { Nombre = req.Nombre.Trim() });

        await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "INSERT",
            $"Alta de especie #{id}: {req.Nombre.Trim()}.", ct);

        return new EspecieDto { Id = id, Nombre = req.Nombre.Trim() };
    }

    public async Task<RazaDto> CreateRazaAsync(RazaRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (req.EspecieId <= 0 || string.IsNullOrWhiteSpace(req.Nombre))
            throw new ArgumentException("Especie y nombre de la raza son obligatorios.");

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var id = await conn.ExecuteScalarAsync<int>(
            "INSERT INTO razas (especie_id, nombre) VALUES (@EspecieId, @Nombre) RETURNING id;",
            new { req.EspecieId, Nombre = req.Nombre.Trim() });

        await _audit.LogAsync(actor.UserId, actor.Rol, "PostgreSQL", "INSERT",
            $"Alta de raza #{id}: {req.Nombre.Trim()} (Especie #{req.EspecieId}).", ct);

        return await conn.QueryFirstAsync<RazaDto>(
            @"SELECT r.id, r.especie_id, e.nombre AS EspecieNombre, r.nombre
              FROM razas r INNER JOIN especies e ON e.id = r.especie_id WHERE r.id = @Id;",
            new { Id = id });
    }
}
