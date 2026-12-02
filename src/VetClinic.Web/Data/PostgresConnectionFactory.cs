using System.Diagnostics;
using Npgsql;
using VetClinic.Web.Models;

namespace VetClinic.Web.Data;

public sealed class PostgresConnectionFactory
{
    private readonly string _connectionString;
    private readonly string _fastConnectionString;
    private long _degradedUntilTicks;

    public PostgresConnectionFactory(IConfiguration configuration)
    {
        var rawConnectionString = configuration.GetConnectionString("SupabasePostgres")
            ?? throw new InvalidOperationException("Falta la cadena de conexión SupabasePostgres.");

        var builder = new NpgsqlConnectionStringBuilder(rawConnectionString);

        // Verificación real del certificado TLS de Supabase (evita ataques de intermediario).
        // Descargar el certificado desde Supabase > Project Settings > Database > SSL Configuration
        // y definir su ruta en la variable de entorno Postgres__RootCertificatePath (o en appsettings).
        var rootCert = configuration["Postgres:RootCertificatePath"];
        if (!string.IsNullOrWhiteSpace(rootCert))
        {
            if (!File.Exists(rootCert))
                throw new FileNotFoundException($"No se encontró el certificado raíz de PostgreSQL: {rootCert}");
            builder.SslMode = SslMode.VerifyFull;
            builder.RootCertificate = rootCert;
        }

        _connectionString = builder.ConnectionString;

        var fastBuilder = new NpgsqlConnectionStringBuilder(_connectionString)
        {
            Timeout = 4,
            CommandTimeout = 5
        };
        _fastConnectionString = fastBuilder.ConnectionString;
    }

    public bool IsRecentlyDown => DateTime.UtcNow.Ticks < Interlocked.Read(ref _degradedUntilTicks);

    public void MarkDown(int seconds = 5) =>
        Interlocked.Exchange(ref _degradedUntilTicks, DateTime.UtcNow.AddSeconds(seconds).Ticks);

    public void MarkHealthy() =>
        Interlocked.Exchange(ref _degradedUntilTicks, 0);

    public NpgsqlConnection CreateConnection() => new(_connectionString);

    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        var conn = new NpgsqlConnection(_connectionString);
        try
        {
            await conn.OpenAsync(ct);
            MarkHealthy();
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    public async Task<NpgsqlConnection> OpenFastConnectionAsync(CancellationToken ct = default)
    {
        var conn = new NpgsqlConnection(_fastConnectionString);
        try
        {
            await conn.OpenAsync(ct);
            MarkHealthy();
            return conn;
        }
        catch
        {
            await conn.DisposeAsync();
            MarkDown();
            throw;
        }
    }

    public async Task<ConnectionStatusDto> PingAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        using var pingCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        pingCts.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            await using var conn = new NpgsqlConnection(_fastConnectionString);
            await conn.OpenAsync(pingCts.Token);
            await using var cmd = new NpgsqlCommand("SELECT 1", conn);
            await cmd.ExecuteScalarAsync(pingCts.Token);
            sw.Stop();
            MarkHealthy();

            return new ConnectionStatusDto
            {
                Connected = true,
                LatencyMs = sw.ElapsedMilliseconds,
                Status = "Conectado",
                Message = "Operativo",
                CheckedAtUtc = DateTime.UtcNow
            };
        }
        catch (Exception)
        {
            sw.Stop();
            MarkDown();
            return new ConnectionStatusDto
            {
                Connected = false,
                LatencyMs = sw.ElapsedMilliseconds,
                Status = "Error",
                Message = "Inactivo",
                CheckedAtUtc = DateTime.UtcNow
            };
        }
    }
}
