using System.Text.Json;
using VetClinic.Web.Models;
using VetClinic.Web.Security;
using VetClinic.Web.Services;

namespace VetClinic.Web.Middleware;

public sealed class SessionAuthMiddleware
{
    public const string SessionItemKey = "SessionContext";
    private readonly RequestDelegate _next;

    public SessionAuthMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    // Rutas permitidas mientras el usuario tenga pendiente cambiar una contraseña de fábrica o débil.
    private static readonly string[] AllowedWhilePasswordChangePending =
    [
        "/api/auth/me", "/api/auth/ping", "/api/auth/change-password", "/api/auth/logout", "/api/auth/timeout"
    ];

    public async Task InvokeAsync(HttpContext context, AuthService authService, LoginProtection protection)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        if (!path.StartsWith("/api", StringComparison.OrdinalIgnoreCase) ||
            path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        var rawToken = context.Request.Headers["X-Session-Id"].FirstOrDefault();
        if (!Guid.TryParse(rawToken, out var sessionId))
        {
            await WriteUnauthorizedAsync(context, "Sesión no proporcionada o inválida.");
            return;
        }

        var touchActivity = !path.Equals("/api/admin/monitor", StringComparison.OrdinalIgnoreCase);
        var session = await authService.ValidateSessionAsync(sessionId, touchActivity, context.RequestAborted);
        if (session is null)
        {
            await WriteUnauthorizedAsync(context, "Su sesión ha expirado o fue cerrada por un administrador.");
            return;
        }

        if (protection.MustChangePassword(session.UserId))
        {
            session.DebeCambiarPassword = true;
            if (!AllowedWhilePasswordChangePending.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    error = "Debe cambiar su contraseña antes de continuar.",
                    code = "CAMBIO_PASSWORD_REQUERIDO"
                }));
                return;
            }
        }

        context.Items[SessionItemKey] = session;
        await _next(context);
    }

    private static async Task WriteUnauthorizedAsync(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = message }));
    }
}

public static class HttpContextSessionExtensions
{
    public static UserSessionContext GetRequiredSession(this HttpContext httpContext)
    {
        return httpContext.Items[SessionAuthMiddleware.SessionItemKey] as UserSessionContext
            ?? throw new UnauthorizedAccessException("Sesión no autenticada.");
    }

    public static UserSessionContext RequireRole(this HttpContext httpContext, params string[] roles)
    {
        var session = httpContext.GetRequiredSession();
        if (!roles.Contains(session.Rol, StringComparer.OrdinalIgnoreCase))
        {
            throw new ForbiddenAccessException("No cuenta con permisos para acceder a este módulo.");
        }
        return session;
    }
}
