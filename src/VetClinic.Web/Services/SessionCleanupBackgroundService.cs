using Dapper;
using VetClinic.Web.Data;

namespace VetClinic.Web.Services;

public sealed class SessionCleanupBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PostgresConnectionFactory _pg;
    private readonly ILogger<SessionCleanupBackgroundService> _logger;

    public SessionCleanupBackgroundService(
        IServiceScopeFactory scopeFactory,
        PostgresConnectionFactory pg,
        ILogger<SessionCleanupBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _pg = pg;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await CleanupExpiredSessionsAsync(stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await CleanupExpiredSessionsAsync(stoppingToken);
        }
    }

    public async Task<int> CleanupExpiredSessionsAsync(CancellationToken ct = default)
    {
        try
        {
            await using var conn = await _pg.OpenConnectionAsync(ct);

            var expired = (await conn.QueryAsync<(Guid SessionId, int UserId, string Email, string Rol)>(
                @"UPDATE sesiones_activas s
                  SET activa = FALSE
                  FROM usuarios u
                  WHERE s.usuario_id = u.id
                    AND s.activa = TRUE
                    AND s.ultima_actividad < NOW() - INTERVAL '70 seconds'
                  RETURNING s.id AS SessionId, s.usuario_id AS UserId, u.email AS Email, u.rol AS Rol;")).ToList();

            if (expired.Count == 0)
            {
                return 0;
            }

            using var scope = _scopeFactory.CreateScope();
            var audit = scope.ServiceProvider.GetRequiredService<AuditService>();

            foreach (var item in expired)
            {
                await audit.LogAsync(
                    item.UserId,
                    item.Rol,
                    "Sistema",
                    "TIMEOUT",
                    $"Sesión cerrada automáticamente por expiración en servidor (>70s) de {item.Email} (Sesión: {item.SessionId}).",
                    ct);
            }

            _logger.LogInformation("Limpieza automática cerró {Count} sesión(es) expirada(s).", expired.Count);
            return expired.Count;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error durante la limpieza periódica de sesiones expiradas.");
            return 0;
        }
    }
}
