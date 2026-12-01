using Dapper;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class AuthService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly AuditService _audit;

    public AuthService(PostgresConnectionFactory pg, AuditService audit)
    {
        _pg = pg;
        _audit = audit;
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
        {
            throw new ArgumentException("Debe ingresar correo electrónico y contraseña.");
        }

        await using var conn = await _pg.OpenConnectionAsync(ct);

        var user = await conn.QueryFirstOrDefaultAsync<UsuarioRecord>(
            @"SELECT u.id, u.email, u.password_hash, u.rol, u.veterinario_id, u.activo, u.creado_en,
                     TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS VeterinarioNombre,
                     v.cedula AS VeterinarioCedula
              FROM usuarios u
              LEFT JOIN veterinarios v ON v.id = u.veterinario_id
              WHERE LOWER(u.email) = LOWER(@Email);",
            new { Email = request.Email.Trim() });

        if (user is null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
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

    public async Task<UserSessionContext?> ValidateSessionAsync(
        Guid sessionId,
        bool touchActivity = true,
        CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);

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
            await _audit.LogAsync(
                expired.UserId,
                expired.Rol,
                "Sistema",
                "TIMEOUT",
                $"Sesión expirada en servidor por inactividad (>70s) de {expired.Email} (Sesión: {sessionId}).",
                ct);
        }

        return null;
    }

    public async Task LogoutAsync(UserSessionContext ctx, bool isTimeout, CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(
            "UPDATE sesiones_activas SET activa = FALSE, ultima_actividad = NOW() WHERE id = @SessionId;",
            new { ctx.SessionId });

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

    public async Task<List<StaffUserDto>> GetStaffAsync(CancellationToken ct = default)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);
        var list = await conn.QueryAsync<StaffUserDto>(
            @"SELECT u.id, u.email, u.rol, u.veterinario_id, u.activo, u.creado_en,
                     NULLIF(TRIM(CONCAT(v.nombre, ' ', v.apellido)), '') AS VeterinarioNombre
              FROM usuarios u
              LEFT JOIN veterinarios v ON v.id = u.veterinario_id
              ORDER BY u.id ASC;");
        return list.ToList();
    }

    public async Task<StaffUserDto> CreateStaffAsync(CreateUserRequest req, UserSessionContext actor, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.Email) || string.IsNullOrWhiteSpace(req.Password))
        {
            throw new ArgumentException("Correo y contraseña obligatorios.");
        }

        if (req.Password.Length < 6)
        {
            throw new ArgumentException("La contraseña debe tener al menos 6 caracteres.");
        }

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
            if (req.Password.Length < 6)
            {
                throw new ArgumentException("La nueva contraseña debe tener al menos 6 caracteres.");
            }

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
        }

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
        await using var conn = await _pg.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<ActiveSessionDto>(
            @"SELECT s.id, s.usuario_id, u.email, u.rol, s.inicio_sesion, s.ultima_actividad, s.activa
              FROM sesiones_activas s
              INNER JOIN usuarios u ON u.id = s.usuario_id
              WHERE s.activa = TRUE
                AND s.ultima_actividad > NOW() - INTERVAL '70 seconds'
              ORDER BY s.ultima_actividad DESC;");
        return rows.ToList();
    }

    public async Task ForceLogoutAsync(Guid sessionId, UserSessionContext actor, CancellationToken ct = default)
    {
        if (sessionId == actor.SessionId)
        {
            throw new InvalidOperationException("Use Cerrar sesión para terminar su sesión actual.");
        }

        await using var conn = await _pg.OpenConnectionAsync(ct);

        var targetEmail = await conn.ExecuteScalarAsync<string?>(
            @"SELECT u.email
              FROM sesiones_activas s
              INNER JOIN usuarios u ON u.id = s.usuario_id
              WHERE s.id = @SessionId AND s.activa = TRUE;",
            new { SessionId = sessionId });

        if (targetEmail is null)
        {
            throw new KeyNotFoundException("La sesión ya no se encuentra activa.");
        }

        await conn.ExecuteAsync(
            "UPDATE sesiones_activas SET activa = FALSE, ultima_actividad = NOW() WHERE id = @SessionId;",
            new { SessionId = sessionId });

        await _audit.LogAsync(
            actor.UserId,
            actor.Rol,
            "PostgreSQL",
            "LOGOUT",
            $"Cierre forzado de sesión {sessionId} ({targetEmail}) ejecutado por {actor.Email}.",
            ct);
    }
}
