using System.Diagnostics;
using Npgsql;
using VetClinic.Web.Models;

namespace VetClinic.Web.Data;

public sealed class PostgresConnectionFactory
{
    private readonly string _connectionString;

    public PostgresConnectionFactory(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("SupabasePostgres")
            ?? throw new InvalidOperationException("Falta la cadena de conexión SupabasePostgres.");
    }

    public NpgsqlConnection CreateConnection() => new(_connectionString);

    public async Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken ct = default)
    {
        var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync(ct);
        return conn;
    }

    public async Task<ConnectionStatusDto> PingAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync(ct);
            await using var cmd = new NpgsqlCommand("SELECT 1", conn);
            await cmd.ExecuteScalarAsync(ct);
            sw.Stop();

            return new ConnectionStatusDto
            {
                Connected = true,
                LatencyMs = sw.ElapsedMilliseconds,
                Status = "Conectado",
                Message = "Supabase PostgreSQL operativo",
                CheckedAtUtc = DateTime.UtcNow
            };
        }
        catch (Exception)
        {
            sw.Stop();
            return new ConnectionStatusDto
            {
                Connected = false,
                LatencyMs = sw.ElapsedMilliseconds,
                Status = "Error",
                Message = "No fue posible establecer conexión con PostgreSQL",
                CheckedAtUtc = DateTime.UtcNow
            };
        }
    }
}
