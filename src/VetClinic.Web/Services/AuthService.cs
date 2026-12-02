using Dapper;
using MongoDB.Driver;
using Npgsql;
using VetClinic.Web.Data;
using VetClinic.Web.Models;
using VetClinic.Web.Security;

namespace VetClinic.Web.Services;

public sealed class AuthService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly AuditService _audit;
    private readonly ILogger<AuthService> _logger;
    private readonly LoginProtection _protection;

    // Hash señuelo: se verifica aunque el correo no exista para que el tiempo de respuesta
    // no revele qué correos están registrados (enumeración de usuarios por tiempo).
    private static readonly string DummyHash = BCrypt.Net.BCrypt.HashPassword("dummy-password-no-real-user");

    public AuthService(
        PostgresConnectionFactory pg,
        MongoContext mongo,
        AuditService audit,
        ILogger<AuthService> logger,
        LoginProtection protection)
    {
        _pg = pg;
        _mongo = mongo;
        _audit = audit;
        _logger = logger;
        _protection = protection;
    }

    private static bool VerifyPassword(string password, string? hash) =>
        BCrypt.Net.BCrypt.Verify(password, string.IsNullOrEmpty(hash) ? DummyHash : hash) && !string.IsNullOrEmpty(hash);

    public async Task<LoginResponse> LoginAsync(LoginRequest request, string? clientIp, CancellationToken ct = default)
    {
        var email = (request.Email ?? string.Empty).Trim();
        if (email.Length > 150) email = email[..150];

        _protection.EnsureNotLocked(email);

        LoginResponse response;
        try
        {
            response = await LoginCoreAsync(request, ct);
        }
        catch (UnauthorizedAccessException ex)
        {
            var lockedNow = _protection.RegisterFailure(email);
            await _audit.LogAsync(
                null,
                null,
                "Sistema",
                lockedNow ? "BLOQUEO_CUENTA" : "LOGIN_FALLIDO",
                lockedNow
                    ? $"Cuenta {email} bloqueada {LoginProtection.LockoutDuration.TotalMinutes:F0} min tras {LoginProtection.MaxFailures} intentos fallidos (IP {clientIp ?? "desconocida"})."
                    : $"Intento de inicio de sesión fallido para {email} (IP {clientIp ?? "desconocida"}): {ex.Message}",
                ct);
            throw;
        }

        _protection.RegisterSuccess(email);

        if (PasswordPolicy.RequiresChange(request.Password))
        {
            _protection.RequirePasswordChange(response.UserId);
            response.DebeCambiarPassword = true;
        }
        else
        {
            _protection.ClearPasswordChange(response.UserId);
        }

        return response;
    }

    private async Task<LoginResponse> LoginCoreAsync(LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            throw new ArgumentException("Debe ingresar correo electrónico y contraseña.");
        }

        var email = request.Email.Trim();

        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);

                var user = await conn.QueryFirstOrDefaultAsync<UsuarioRecord>(
                    @"SELECT u.id, u.email, u.password_hash, u.rol, u.veterinario_id, u.activo, u.creado_en,
                             TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS VeterinarioNombre,
                             v.cedula AS VeterinarioCedula
                      FROM usuarios u
                      LEFT JOIN veterinarios v ON v.id = u.veterinario_id
                      WHERE LOWER(u.email) = LOWER(@Email);",
                    new { Email = email });

                var passwordOk = VerifyPassword(request.Password, user?.PasswordHash);
                if (user is null || !passwordOk)
                {
                    throw new UnauthorizedAccessException("Credenciales incorrectas.");
                }

                if (!user.Activo)
                {
                    throw new UnauthorizedAccessException("Usuario desactivado. Contacte al administrador.");
                }

                var sessionId = await conn.ExecuteScalarAsync<Guid>(
                    @"INSERT INTO sesiones_activas (usuario_id, inicio_sesion, ultima_actividad, activa)
                      VALUES (@UsuarioId, NOW(), NOW(), TRUE)
                      RETURNING id;",
                    new { UsuarioId = user.Id });

                var displayName = !string.IsNullOrWhiteSpace(user.VeterinarioNombre)
                    ? user.VeterinarioNombre
                    : user.Email;

                await MirrorUserAndSessionToMongoAsync(user, displayName, sessionId, ct);

                await _audit.LogAsync(
                    user.Id,
                    user.Rol,
                    "Sistema",
                    "LOGIN",
                    $"Inicio de sesión exitoso de {user.Email} (Sesión: {sessionId}).",
                    ct);

                return new LoginResponse
                {
                    SessionId = sessionId,
                    UserId = user.Id,
                    Email = user.Email,
                    Rol = user.Rol,
                    VeterinarioId = user.VeterinarioId,
                    NombreMostrar = displayName
                };
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                _logger.LogWarning(ex, "PostgreSQL no disponible en LoginAsync; activando failover a MongoDB Atlas.");
            }
        }

        return await LoginViaMongoFailoverAsync(email, request.Password, ct);
    }

    private async Task<LoginResponse> LoginViaMongoFailoverAsync(string email, string password, CancellationToken ct)
    {
        var normalized = email.ToLowerInvariant();
        var user = await _mongo.UsuariosAuth
            .Find(x => x.Email == normalized)
            .FirstOrDefaultAsync(ct);

        var passwordOk = VerifyPassword(password, user?.PasswordHash);
        if (user is null || !passwordOk)
        {
            throw new UnauthorizedAccessException("Credenciales incorrectas.");
        }

        if (!user.Activo)
        {
            throw new UnauthorizedAccessException("Usuario desactivado. Contacte al administrador.");
        }

        if (!string.Equals(user.Rol, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "PostgreSQL no está disponible temporalmente. Solo el rol Admin puede ingresar en modo contingencia.");
        }

        var now = DateTime.UtcNow;
        var sessionId = Guid.NewGuid();
        var failoverSession = new SesionFailoverMongo
        {
            Id = sessionId.ToString("D"),
            UsuarioId = user.SqlId,
            Email = user.Email,
            Rol = user.Rol,
            VeterinarioId = user.VeterinarioId,
            NombreMostrar = string.IsNullOrWhiteSpace(user.NombreMostrar) ? user.Email : user.NombreMostrar,
            InicioSesion = now,
            UltimaActividad = now,
            Activa = true
        };

        await _mongo.SesionesFailover.InsertOneAsync(failoverSession, cancellationToken: ct);

        await _audit.LogAsync(
            user.SqlId,
            user.Rol,
            "MongoDB",
            "LOGIN",
            $"Inicio de sesión en modo contingencia (MongoDB failover) de {user.Email} (Sesión: {sessionId}).",
            ct);

        return new LoginResponse
        {
            SessionId = sessionId,
            UserId = user.SqlId,
            Email = user.Email,
            Rol = user.Rol,
            VeterinarioId = user.VeterinarioId,
            NombreMostrar = failoverSession.NombreMostrar
        };
    }

    public async Task<UserSessionContext?> ValidateSessionAsync(
        Guid sessionId,
        bool touchActivity = true,
        CancellationToken ct = default)
    {
        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);

                var ctx = await conn.QueryFirstOrDefaultAsync<UserSessionContext>(
                    @"SELECT s.id AS SessionId,
                             u.id AS UserId,
                             u.email AS Email,
                             u.rol AS Rol,
                             u.veterinario_id AS VeterinarioId,
                             COALESCE(NULLIF(TRIM(CONCAT(v.nombre, ' ', v.apellido)), ''), u.email) AS NombreMostrar
                      FROM sesiones_activas s
                      INNER JOIN usuarios u ON u.id = s.usuario_id
                      LEFT JOIN veterinarios v ON v.id = u.veterinario_id
                      WHERE s.id = @SessionId
                        AND s.activa = TRUE
                        AND u.activo = TRUE
                        AND s.ultima_actividad > NOW() - INTERVAL '70 seconds';",
                    new { SessionId = sessionId });

                if (ctx is not null)
                {
                    if (touchActivity)
                    {
                        await conn.ExecuteAsync(
                            "UPDATE sesiones_activas SET ultima_actividad = NOW() WHERE id = @SessionId;",
                            new { SessionId = sessionId });
                        await TouchMongoSessionBestEffortAsync(sessionId, ct);
                    }
                    return ctx;
                }

                var expired = await conn.QueryFirstOrDefaultAsync<(int UserId, string Email, string Rol)>(
                    @"UPDATE sesiones_activas s
                      SET activa = FALSE
                      FROM usuarios u
                      WHERE s.usuario_id = u.id
                        AND s.id = @SessionId
                        AND s.activa = TRUE
                        AND s.ultima_actividad <= NOW() - INTERVAL '70 seconds'
                      RETURNING u.id AS UserId, u.email AS Email, u.rol AS Rol;",
                    new { SessionId = sessionId });

                if (expired != default)
                {
                    await CloseMongoSessionBestEffortAsync(sessionId, ct);
                    await _audit.LogAsync(
                        expired.UserId,
                        expired.Rol,
                        "Sistema",
                        "TIMEOUT",
                        $"Sesión expirada en servidor por inactividad (>70s) de {expired.Email} (Sesión: {sessionId}).",
                        ct);
                    return null;
                }

                // Si la sesión nació en modo contingencia (MongoDB) y PostgreSQL ya volvió, la promovemos.
                return await ValidateViaMongoFailoverAsync(sessionId, touchActivity, conn, ct);
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                _logger.LogWarning(ex, "PostgreSQL no disponible en ValidateSessionAsync; validando contra MongoDB failover.");
            }
        }

        return await ValidateViaMongoFailoverAsync(sessionId, touchActivity, pgConn: null, ct);
    }

    private async Task<UserSessionContext?> ValidateViaMongoFailoverAsync(
        Guid sessionId,
        bool touchActivity,
        NpgsqlConnection? pgConn,
        CancellationToken ct)
    {
        var sid = sessionId.ToString("D");
        var sessionDoc = await _mongo.SesionesFailover
            .Find(x => x.Id == sid && x.Activa)
            .FirstOrDefaultAsync(ct);

        if (sessionDoc is null)
        {
            return null;
        }

        var now = DateTime.UtcNow;
        if (sessionDoc.UltimaActividad <= now.AddSeconds(-70))
        {
            await _mongo.SesionesFailover.UpdateOneAsync(
                x => x.Id == sid,
                Builders<SesionFailoverMongo>.Update.Set(x => x.Activa, false),
                cancellationToken: ct);

            await _audit.LogAsync(
                sessionDoc.UsuarioId,
                sessionDoc.Rol,
                "MongoDB",
                "TIMEOUT",
                $"Sesión expirada en failover por inactividad (>70s) de {sessionDoc.Email} (Sesión: {sessionId}).",
                ct);
            return null;
        }

        var authDoc = await _mongo.UsuariosAuth
            .Find(x => x.Email == sessionDoc.Email.ToLowerInvariant())
            .FirstOrDefaultAsync(ct);

        if (authDoc is not null && !authDoc.Activo)
        {
            await CloseMongoSessionBestEffortAsync(sessionId, ct);
            return null;
        }

        if (pgConn is not null && !string.Equals(sessionDoc.Rol, "Admin", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (touchActivity)
        {
            await _mongo.SesionesFailover.UpdateOneAsync(
                x => x.Id == sid,
                Builders<SesionFailoverMongo>.Update.Set(x => x.UltimaActividad, now),
                cancellationToken: ct);
        }

        if (pgConn is not null)
        {
            try
            {
                await pgConn.ExecuteAsync(
                    @"INSERT INTO sesiones_activas (id, usuario_id, inicio_sesion, ultima_actividad, activa)
                      VALUES (@Id, @UserId, @Inicio, @Ultima, TRUE)
                      ON CONFLICT (id) DO UPDATE SET ultima_actividad = EXCLUDED.ultima_actividad;",
                    new
                    {
                        Id = sessionId,
                        UserId = sessionDoc.UsuarioId,
                        Inicio = sessionDoc.InicioSesion,
                        Ultima = touchActivity ? now : sessionDoc.UltimaActividad
                    });
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "No se pudo promover sesión failover a PostgreSQL.");
            }
        }

        return new UserSessionContext
        {
            SessionId = sessionId,
            UserId = sessionDoc.UsuarioId,
            Email = sessionDoc.Email,
            Rol = sessionDoc.Rol,
            VeterinarioId = sessionDoc.VeterinarioId,
            NombreMostrar = sessionDoc.NombreMostrar
        };
    }

    public async Task LogoutAsync(UserSessionContext ctx, bool isTimeout, CancellationToken ct = default)
    {
        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);
                await conn.ExecuteAsync(
                    "UPDATE sesiones_activas SET activa = FALSE, ultima_actividad = NOW() WHERE id = @SessionId;",
                    new { ctx.SessionId });
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                _logger.LogWarning(ex, "PostgreSQL no disponible durante LogoutAsync; cerrando sesión en MongoDB failover.");
            }
        }

        await CloseMongoSessionBestEffortAsync(ctx.SessionId, ct);

        await _audit.LogAsync(
            ctx.UserId,
            ctx.Rol,
            "Sistema",
            isTimeout ? "TIMEOUT" : "LOGOUT",
            isTimeout
                ? $"Cierre automático por inactividad (60s) de {ctx.Email} (Sesión: {ctx.SessionId})."
                : $"Cierre de sesión manual de {ctx.Email} (Sesión: {ctx.SessionId}).",
            ct);
    }

    public async Task ChangeOwnPasswordAsync(UserSessionContext session, ChangePasswordRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(req.PasswordActual) || string.IsNullOrEmpty(req.PasswordNueva))
        {
            throw new ArgumentException("Debe capturar la contraseña actual y la nueva.");
        }

        if (req.PasswordActual == req.PasswordNueva)
        {
            throw new ArgumentException("La nueva contraseña debe ser diferente a la actual.");
        }

        PasswordPolicy.Validate(req.PasswordNueva);

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var hash = await conn.ExecuteScalarAsync<string?>(
            "SELECT password_hash FROM usuarios WHERE id = @Id AND activo = TRUE;",
            new { Id = session.UserId });

        if (!VerifyPassword(req.PasswordActual, hash))
        {
            // ArgumentException (400) y no 401: una contraseña actual mal escrita no debe cerrar la sesión.
            throw new ArgumentException("La contraseña actual es incorrecta.");
        }

        await conn.ExecuteAsync(
            "UPDATE usuarios SET password_hash = @Hash WHERE id = @Id;",
            new { Hash = BCrypt.Net.BCrypt.HashPassword(req.PasswordNueva), Id = session.UserId });

        await SyncSingleUserToMongoAsync(conn, session.UserId, ct);
        _protection.ClearPasswordChange(session.UserId);

        await _audit.LogAsync(
            session.UserId,
            session.Rol,
            "PostgreSQL",
            "CAMBIO_PASSWORD",
            $"El usuario {session.Email} cambió su contraseña.",
            ct);
    }

    public async Task<List<StaffUserDto>> GetStaffAsync(CancellationToken ct = default)
    {
        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);
                var list = await conn.QueryAsync<StaffUserDto>(
                    @"SELECT u.id, u.email, u.rol, u.veterinario_id, u.activo, u.creado_en,
                             NULLIF(TRIM(CONCAT(v.nombre, ' ', v.apellido)), '') AS VeterinarioNombre
                      FROM usuarios u
                      LEFT JOIN veterinarios v ON v.id = u.veterinario_id
                      ORDER BY u.id ASC;");
                _pg.MarkHealthy();
                return list.ToList();
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                _pg.MarkDown();
                _logger.LogWarning(ex, "PostgreSQL no disponible en GetStaffAsync; usando usuarios_auth de MongoDB.");
            }
        }

        try
        {
            var mongoUsers = await _mongo.UsuariosAuth
                .Find(Builders<UsuarioAuthMongo>.Filter.Empty)
                .SortBy(x => x.SqlId)
                .ToListAsync(ct);
            _mongo.MarkHealthy();

            return mongoUsers.Select(u => new StaffUserDto
            {
                Id = u.SqlId,
                Email = u.Email,
                Rol = u.Rol,
                VeterinarioId = u.VeterinarioId,
                VeterinarioNombre = u.VeterinarioId.HasValue &&
                    !string.Equals(u.NombreMostrar, u.Email, StringComparison.OrdinalIgnoreCase)
                    ? u.NombreMostrar
                    : null,
                Activo = u.Activo,
                CreadoEn = u.ActualizadoEn
            }).ToList();
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException)
        {
            _mongo.MarkDown();
            throw;
        }
    }

    public async Task<StaffUserDto> CreateStaffAsync(CreateUserRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
        {
            throw new ArgumentException("Correo y contraseña obligatorios.");
        }

        PasswordPolicy.Validate(req.Password);

        if (req.Rol is not ("Admin" or "Recepcionista" or "Doctor"))
        {
            throw new ArgumentException("Rol inválido. Debe ser Admin, Recepcionista o Doctor.");
        }

        if (req.Rol == "Doctor" && req.VeterinarioId is null)
        {
            throw new ArgumentException("Debe asociar un veterinario al crear un usuario con rol Doctor.");
        }

        var email = req.Email.Trim().ToLowerInvariant();
        var hash = BCrypt.Net.BCrypt.HashPassword(req.Password);

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var exists = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM usuarios WHERE LOWER(email) = @Email;",
            new { Email = email });

        if (exists > 0)
        {
            throw new InvalidOperationException("Ya existe un usuario registrado con ese correo electrónico.");
        }

        if (req.VeterinarioId is not null)
        {
            var vetExists = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM veterinarios WHERE id = @VetId;",
                new { VetId = req.VeterinarioId });
            if (vetExists == 0)
            {
                throw new ArgumentException("El veterinario seleccionado no existe.");
            }
        }

        var newId = await conn.ExecuteScalarAsync<int>(
            @"INSERT INTO usuarios (email, password_hash, rol, veterinario_id, activo)
              VALUES (@Email, @Hash, @Rol, @VetId, TRUE)
              RETURNING id;",
            new
            {
                Email = email,
                Hash = hash,
                req.Rol,
                VetId = req.Rol == "Doctor" ? req.VeterinarioId : null
            });

        await SyncSingleUserToMongoAsync(conn, newId, ct);

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "INSERT",
            $"Alta de usuario interno #{newId} ({email}, rol {req.Rol}).",
            ct);

        return (await GetStaffAsync(ct)).First(x => x.Id == newId);
    }

    public async Task<StaffUserDto> UpdateStaffAsync(int id, UpdateUserRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Email))
        {
            throw new ArgumentException("El correo es obligatorio.");
        }

        if (req.Rol is not ("Admin" or "Recepcionista" or "Doctor"))
        {
            throw new ArgumentException("Rol inválido.");
        }

        if (id == actor.UserId && !req.Activo)
        {
            throw new InvalidOperationException("No puedes desactivar tu propia cuenta de administrador.");
        }

        if (id == actor.UserId && req.Rol != "Admin")
        {
            throw new InvalidOperationException("No puedes cambiar tu propio rol de administrador.");
        }

        if (req.Rol == "Doctor" && req.VeterinarioId is null)
        {
            throw new ArgumentException("El rol Doctor requiere un veterinario asignado.");
        }

        await using var conn = await _pg.OpenConnectionAsync(ct);

        var current = await conn.QueryFirstOrDefaultAsync<UsuarioRecord>(
            "SELECT id, email, rol, activo FROM usuarios WHERE id = @Id;",
            new { Id = id });

        if (current is null)
        {
            throw new KeyNotFoundException("Usuario no encontrado.");
        }

        var email = req.Email.Trim().ToLowerInvariant();
        var emailConflict = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM usuarios WHERE LOWER(email) = @Email AND id <> @Id;",
            new { Email = email, Id = id });

        if (emailConflict > 0)
        {
            throw new InvalidOperationException("Otro usuario ya utiliza ese correo electrónico.");
        }

        var vetId = req.Rol == "Doctor" ? req.VeterinarioId : null;

        if (!string.IsNullOrWhiteSpace(req.Password))
        {
            PasswordPolicy.Validate(req.Password);

            var newHash = BCrypt.Net.BCrypt.HashPassword(req.Password);
            await conn.ExecuteAsync(
                @"UPDATE usuarios
                  SET email = @Email, password_hash = @Hash, rol = @Rol, veterinario_id = @VetId, activo = @Activo
                  WHERE id = @Id;",
                new { Id = id, Email = email, Hash = newHash, req.Rol, VetId = vetId, req.Activo });
        }
        else
        {
            await conn.ExecuteAsync(
                @"UPDATE usuarios
                  SET email = @Email, rol = @Rol, veterinario_id = @VetId, activo = @Activo
                  WHERE id = @Id;",
                new { Id = id, Email = email, req.Rol, VetId = vetId, req.Activo });
        }

        if (!req.Activo)
        {
            await conn.ExecuteAsync(
                "UPDATE sesiones_activas SET activa = FALSE WHERE usuario_id = @Id AND activa = TRUE;",
                new { Id = id });
            await CloseUserMongoSessionsBestEffortAsync(id, ct);
        }

        await SyncSingleUserToMongoAsync(conn, id, ct);

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "UPDATE",
            $"Actualización de usuario #{id} ({email}, rol {req.Rol}, activo={req.Activo}).",
            ct);

        return (await GetStaffAsync(ct)).First(x => x.Id == id);
    }

    public async Task DeactivateStaffAsync(int id, UserSessionContext actor, CancellationToken ct = default)
    {
        if (id == actor.UserId)
        {
            throw new InvalidOperationException("No puedes desactivar tu propia cuenta de administrador.");
        }

        await using var conn = await _pg.OpenConnectionAsync(ct);
        var email = await conn.ExecuteScalarAsync<string?>(
            "SELECT email FROM usuarios WHERE id = @Id;",
            new { Id = id });

        if (email is null)
        {
            throw new KeyNotFoundException("Usuario no encontrado.");
        }

        await conn.ExecuteAsync(
            "UPDATE usuarios SET activo = FALSE WHERE id = @Id;",
            new { Id = id });
        await conn.ExecuteAsync(
            "UPDATE sesiones_activas SET activa = FALSE WHERE usuario_id = @Id AND activa = TRUE;",
            new { Id = id });

        await SyncSingleUserToMongoAsync(conn, id, ct);
        await CloseUserMongoSessionsBestEffortAsync(id, ct);

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "UPDATE",
            $"Baja lógica (activo = false) del usuario #{id} ({email}).",
            ct);
    }

    public async Task<List<ActiveSessionDto>> GetActiveSessionsAsync(CancellationToken ct = default)
    {
        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);
                var rows = await conn.QueryAsync<ActiveSessionDto>(
                    @"SELECT s.id, s.usuario_id, u.email, u.rol, s.inicio_sesion, s.ultima_actividad, s.activa
                      FROM sesiones_activas s
                      INNER JOIN usuarios u ON u.id = s.usuario_id
                      WHERE s.activa = TRUE
                        AND s.ultima_actividad > NOW() - INTERVAL '70 seconds'
                      ORDER BY s.ultima_actividad DESC;");
                _pg.MarkHealthy();
                return rows.ToList();
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                _pg.MarkDown();
                _logger.LogWarning(ex, "PostgreSQL no disponible en GetActiveSessionsAsync; usando sesiones_failover de MongoDB.");
            }
        }

        try
        {
            var cutoff = DateTime.UtcNow.AddSeconds(-70);
            var docs = await _mongo.SesionesFailover
                .Find(x => x.Activa && x.UltimaActividad > cutoff)
                .SortByDescending(x => x.UltimaActividad)
                .ToListAsync(ct);
            _mongo.MarkHealthy();

            return docs.Select(s => new ActiveSessionDto
            {
                Id = Guid.TryParse(s.Id, out var g) ? g : Guid.Empty,
                UsuarioId = s.UsuarioId,
                Email = s.Email,
                Rol = s.Rol,
                InicioSesion = s.InicioSesion,
                UltimaActividad = s.UltimaActividad,
                Activa = s.Activa
            }).ToList();
        }
        catch (Exception ex) when (ex is MongoException or TimeoutException)
        {
            _mongo.MarkDown();
            throw;
        }
    }

    public async Task ForceLogoutAsync(Guid sessionId, UserSessionContext actor, CancellationToken ct = default)
    {
        if (sessionId == actor.SessionId)
        {
            throw new InvalidOperationException("Use Cerrar sesión para terminar su sesión actual.");
        }

        string? targetEmail = null;
        var sourceDb = "PostgreSQL";
        var pgHandled = false;

        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);

                targetEmail = await conn.ExecuteScalarAsync<string?>(
                    @"SELECT u.email
                      FROM sesiones_activas s
                      INNER JOIN usuarios u ON u.id = s.usuario_id
                      WHERE s.id = @SessionId AND s.activa = TRUE;",
                    new { SessionId = sessionId });

                if (targetEmail is not null)
                {
                    await conn.ExecuteAsync(
                        "UPDATE sesiones_activas SET activa = FALSE, ultima_actividad = NOW() WHERE id = @SessionId;",
                        new { SessionId = sessionId });
                }

                _pg.MarkHealthy();
                pgHandled = true;
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                _pg.MarkDown();
                _logger.LogWarning(ex, "PostgreSQL no disponible en ForceLogoutAsync; cerrando sesión en MongoDB failover.");
            }
        }

        if (targetEmail is null && !_mongo.IsRecentlyDown)
        {
            try
            {
                var mongoSession = await _mongo.SesionesFailover
                    .Find(x => x.Id == sessionId.ToString("D") && x.Activa)
                    .FirstOrDefaultAsync(ct);

                _mongo.MarkHealthy();
                if (mongoSession is not null)
                {
                    targetEmail = mongoSession.Email;
                    if (!pgHandled)
                    {
                        sourceDb = "MongoDB";
                    }
                }
            }
            catch (Exception ex) when (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
                if (!pgHandled) throw;
            }
        }

        if (targetEmail is null)
        {
            throw new KeyNotFoundException("La sesión ya no se encuentra activa.");
        }

        await CloseMongoSessionBestEffortAsync(sessionId, ct);

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            sourceDb,
            "LOGOUT",
            $"Cierre forzado de sesión {sessionId} ({targetEmail}) ejecutado por {actor.Email}.",
            ct);
    }

    private async Task MirrorUserAndSessionToMongoAsync(
        UsuarioRecord user,
        string displayName,
        Guid sessionId,
        CancellationToken ct)
    {
        if (_mongo.IsRecentlyDown) return;

        try
        {
            var now = DateTime.UtcNow;
            var email = user.Email.Trim().ToLowerInvariant();
            await _mongo.UsuariosAuth.UpdateOneAsync(
                Builders<UsuarioAuthMongo>.Filter.Eq(x => x.Email, email),
                Builders<UsuarioAuthMongo>.Update
                    .Set(x => x.SqlId, user.Id)
                    .Set(x => x.Email, email)
                    .Set(x => x.PasswordHash, user.PasswordHash)
                    .Set(x => x.Rol, user.Rol)
                    .Set(x => x.VeterinarioId, user.VeterinarioId)
                    .Set(x => x.NombreMostrar, displayName)
                    .Set(x => x.Activo, user.Activo)
                    .Set(x => x.ActualizadoEn, now),
                new UpdateOptions { IsUpsert = true },
                ct);

            await _mongo.SesionesFailover.ReplaceOneAsync(
                x => x.Id == sessionId.ToString("D"),
                new SesionFailoverMongo
                {
                    Id = sessionId.ToString("D"),
                    UsuarioId = user.Id,
                    Email = email,
                    Rol = user.Rol,
                    VeterinarioId = user.VeterinarioId,
                    NombreMostrar = displayName,
                    InicioSesion = now,
                    UltimaActividad = now,
                    Activa = true
                },
                new ReplaceOptions { IsUpsert = true },
                ct);

            _mongo.MarkHealthy();
        }
        catch (Exception ex)
        {
            if (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
            }
            _logger.LogDebug(ex, "No se pudo replicar la sesión en MongoDB failover.");
        }
    }

    private async Task SyncSingleUserToMongoAsync(NpgsqlConnection conn, int userId, CancellationToken ct)
    {
        if (_mongo.IsRecentlyDown) return;

        try
        {
            var user = await conn.QueryFirstOrDefaultAsync<UsuarioRecord>(
                @"SELECT u.id, u.email, u.password_hash, u.rol, u.veterinario_id, u.activo, u.creado_en,
                         TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS VeterinarioNombre
                  FROM usuarios u
                  LEFT JOIN veterinarios v ON v.id = u.veterinario_id
                  WHERE u.id = @Id;",
                new { Id = userId });

            if (user is null) return;

            var email = user.Email.Trim().ToLowerInvariant();
            var display = !string.IsNullOrWhiteSpace(user.VeterinarioNombre) ? user.VeterinarioNombre : email;

            await _mongo.UsuariosAuth.UpdateOneAsync(
                Builders<UsuarioAuthMongo>.Filter.Eq(x => x.SqlId, user.Id),
                Builders<UsuarioAuthMongo>.Update
                    .Set(x => x.SqlId, user.Id)
                    .Set(x => x.Email, email)
                    .Set(x => x.PasswordHash, user.PasswordHash)
                    .Set(x => x.Rol, user.Rol)
                    .Set(x => x.VeterinarioId, user.VeterinarioId)
                    .Set(x => x.NombreMostrar, display)
                    .Set(x => x.Activo, user.Activo)
                    .Set(x => x.ActualizadoEn, DateTime.UtcNow),
                new UpdateOptions { IsUpsert = true },
                ct);

            _mongo.MarkHealthy();
        }
        catch (Exception ex)
        {
            if (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
            }
            _logger.LogDebug(ex, "No se pudo sincronizar usuario #{UserId} a MongoDB usuarios_auth.", userId);
        }
    }

    private async Task TouchMongoSessionBestEffortAsync(Guid sessionId, CancellationToken ct)
    {
        if (_mongo.IsRecentlyDown) return;

        try
        {
            await _mongo.SesionesFailover.UpdateOneAsync(
                x => x.Id == sessionId.ToString("D") && x.Activa,
                Builders<SesionFailoverMongo>.Update.Set(x => x.UltimaActividad, DateTime.UtcNow),
                cancellationToken: ct);
            _mongo.MarkHealthy();
        }
        catch (Exception ex)
        {
            if (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
            }
        }
    }

    private async Task CloseMongoSessionBestEffortAsync(Guid sessionId, CancellationToken ct)
    {
        if (_mongo.IsRecentlyDown) return;

        try
        {
            await _mongo.SesionesFailover.UpdateOneAsync(
                x => x.Id == sessionId.ToString("D"),
                Builders<SesionFailoverMongo>.Update.Set(x => x.Activa, false),
                cancellationToken: ct);
            _mongo.MarkHealthy();
        }
        catch (Exception ex)
        {
            if (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
            }
        }
    }

    private async Task CloseUserMongoSessionsBestEffortAsync(int userId, CancellationToken ct)
    {
        if (_mongo.IsRecentlyDown) return;

        try
        {
            await _mongo.SesionesFailover.UpdateManyAsync(
                x => x.UsuarioId == userId && x.Activa,
                Builders<SesionFailoverMongo>.Update.Set(x => x.Activa, false),
                cancellationToken: ct);
            _mongo.MarkHealthy();
        }
        catch (Exception ex)
        {
            if (ex is MongoException or TimeoutException)
            {
                _mongo.MarkDown();
            }
        }
    }
}
