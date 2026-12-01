using Dapper;
using MongoDB.Driver;
using VetClinic.Web.Data;
using VetClinic.Web.Models;

namespace VetClinic.Web.Services;

public sealed class MonitorService
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;

    public MonitorService(PostgresConnectionFactory pg, MongoContext mongo)
    {
        _pg = pg;
        _mongo = mongo;
    }

    public async Task<MonitorDashboardDto> GetDashboardAsync(CancellationToken ct = default)
    {
        var pgPingTask = _pg.PingAsync(ct);
        var mongoPingTask = _mongo.PingAsync(ct);
        await Task.WhenAll(pgPingTask, mongoPingTask);

        var pgStatus = pgPingTask.Result;
        var mongoStatus = mongoPingTask.Result;

        int citasHoy = 0;
        int usuariosActivos = 0;
        int sesionesActivas = 0;
        long registrosSql = 0;
        int pendientesMigrar = 0;
        long documentosNoSql = 0;

        if (pgStatus.Connected)
        {
            var startUtc = DateTime.SpecifyKind(DateTime.Today, DateTimeKind.Local).ToUniversalTime();
            var endUtc = DateTime.SpecifyKind(DateTime.Today.AddDays(1), DateTimeKind.Local).ToUniversalTime();

            await using var conn = await _pg.OpenConnectionAsync(ct);
            citasHoy = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM citas WHERE fecha_hora >= @Start AND fecha_hora < @End;",
                new { Start = startUtc, End = endUtc });
            usuariosActivos = await conn.ExecuteScalarAsync<int>(
                @"SELECT COUNT(DISTINCT usuario_id)
                  FROM sesiones_activas
                  WHERE activa = TRUE
                    AND ultima_actividad > NOW() - INTERVAL '70 seconds';");
            sesionesActivas = await conn.ExecuteScalarAsync<int>(
                @"SELECT COUNT(*)
                  FROM sesiones_activas
                  WHERE activa = TRUE
                    AND ultima_actividad > NOW() - INTERVAL '70 seconds';");
            pendientesMigrar = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM citas WHERE estado = 'Finalizada' AND migrado_nosql = FALSE;");
            registrosSql = await conn.ExecuteScalarAsync<long>(
                @"SELECT
                    (SELECT COUNT(*) FROM duenos) +
                    (SELECT COUNT(*) FROM mascotas) +
                    (SELECT COUNT(*) FROM citas) +
                    (SELECT COUNT(*) FROM recetas) +
                    (SELECT COUNT(*) FROM pagos) +
                    (SELECT COUNT(*) FROM usuarios);");
        }

        if (mongoStatus.Connected)
        {
            var expCount = await _mongo.Expedientes.CountDocumentsAsync(FilterDefinition<ExpedienteClinicoDoc>.Empty, cancellationToken: ct);
            var logCount = await _mongo.AuditoriaLogs.CountDocumentsAsync(FilterDefinition<AuditoriaLogMongo>.Empty, cancellationToken: ct);
            documentosNoSql = expCount + logCount;

            if (!pgStatus.Connected)
            {
                var cutoff = DateTime.UtcNow.AddSeconds(-70);
                var activeFailover = await _mongo.SesionesFailover
                    .Find(x => x.Activa && x.UltimaActividad > cutoff)
                    .ToListAsync(ct);
                sesionesActivas = activeFailover.Count;
                usuariosActivos = activeFailover.Select(x => x.UsuarioId).Distinct().Count();
            }
        }

        return new MonitorDashboardDto
        {
            Postgres = pgStatus,
            Mongo = mongoStatus,
            CitasHoy = citasHoy,
            UsuariosActivos = usuariosActivos,
            SesionesActivas = sesionesActivas,
            RegistrosSql = registrosSql,
            DocumentosNoSql = documentosNoSql,
            PendientesMigrar = pendientesMigrar
        };
    }
}
