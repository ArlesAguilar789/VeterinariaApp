using Dapper;
using MongoDB.Driver;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class SessionCleanupBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly ILogger<SessionCleanupBackgroundService> _logger;

    public SessionCleanupBackgroundService(
        IServiceScopeFactory scopeFactory,
        PostgresConnectionFactory pg,
        MongoContext mongo,
        ILogger<SessionCleanupBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _pg = pg;
        _mongo = mongo;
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
        int totalClosed = 0;

        if (!_pg.IsRecentlyDown)
        {
            try
            {
                await using var conn = await _pg.OpenFastConnectionAsync(ct);

                var expired = (await conn.QueryAsync<(Guid SessionId, int UserId, string Email, string Rol)>(
                    @"UPDATE sesiones_activas s
                      SET activa = FALSE
                      FROM usuarios u
                      WHERE s.usuario_id = u.id
                        AND s.activa = TRUE
                        AND s.ultima_actividad < NOW() - INTERVAL '70 seconds'
                      RETURNING s.id AS SessionId, s.usuario_id AS UserId, u.email AS Email, u.rol AS Rol;")).ToList();

                if (expired.Count > 0)
                {
                    using var scope = _scopeFactory.CreateScope();
                    var audit = scope.ServiceProvider.GetRequiredService<AuditService>();

                    foreach (var item in expired)
                    {
                        await _mongo.SesionesFailover.UpdateOneAsync(
                            x => x.Id == item.SessionId.ToString("D"),
                            Builders<SesionFailoverMongo>.Update.Set(x => x.Activa, false),
                            cancellationToken: ct);

                        await audit.LogAsync(
                            item.UserId,
                            item.Rol,
                            "Sistema",
                            "TIMEOUT",
                            $"Sesión cerrada automáticamente por expiración en servidor (>70s) de {item.Email} (Sesión: {item.SessionId}).",
                            ct);
                    }

                    totalClosed += expired.Count;
                    _logger.LogInformation("Limpieza automática cerró {Count} sesión(es) expirada(s) en PostgreSQL.", expired.Count);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return totalClosed;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "PostgreSQL no disponible durante limpieza periódica de sesiones.");
            }
        }

        try
        {
            var cutoff = DateTime.UtcNow.AddSeconds(-70);
            var expiredMongo = await _mongo.SesionesFailover
                .Find(x => x.Activa && x.UltimaActividad <= cutoff)
                .ToListAsync(ct);

            if (expiredMongo.Count > 0)
            {
                using var scope = _scopeFactory.CreateScope();
                var audit = scope.ServiceProvider.GetRequiredService<AuditService>();

                foreach (var s in expiredMongo)
                {
                    var upd = await _mongo.SesionesFailover.UpdateOneAsync(
                        x => x.Id == s.Id && x.Activa,
                        Builders<SesionFailoverMongo>.Update.Set(x => x.Activa, false),
                        cancellationToken: ct);

                    if (upd.ModifiedCount > 0 && totalClosed == 0)
                    {
                        await audit.LogAsync(
                            s.UsuarioId,
                            s.Rol,
                            "MongoDB",
                            "TIMEOUT",
                            $"Sesión failover cerrada automáticamente por expiración (>70s) de {s.Email} (Sesión: {s.Id}).",
                            ct);
                        totalClosed++;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "No se pudo ejecutar limpieza en sesiones_failover de MongoDB.");
        }

        return totalClosed;
    }
}
