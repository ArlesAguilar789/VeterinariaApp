using System.Diagnostics;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using VetClinic.Web.Models;
using MongoDbOptions = VetClinic.Web.Configuration.MongoDatabaseSettings;

namespace VetClinic.Web.Data;

public sealed class MongoContext
{
    private readonly IMongoDatabase _database;
    private readonly MongoDbOptions _settings;
    private long _downUntilUtcTicks;

    public bool IsRecentlyDown => Volatile.Read(ref _downUntilUtcTicks) > DateTime.UtcNow.Ticks;

    public void MarkDown(int seconds = 5)
    {
        Volatile.Write(ref _downUntilUtcTicks, DateTime.UtcNow.AddSeconds(seconds).Ticks);
    }

    public void MarkHealthy()
    {
        Volatile.Write(ref _downUntilUtcTicks, 0);
    }

    public MongoContext(IConfiguration configuration, IOptions<MongoDbOptions> options)
    {
        _settings = options.Value;
        var connectionString = configuration.GetConnectionString("MongoAtlas")
            ?? throw new InvalidOperationException("Falta la cadena de conexión MongoAtlas.");

        var clientSettings = MongoClientSettings.FromConnectionString(connectionString);
        clientSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(4);
        clientSettings.ConnectTimeout = TimeSpan.FromSeconds(4);

        var client = new MongoClient(clientSettings);
        _database = client.GetDatabase(_settings.DatabaseName);
    }

    public IMongoDatabase Database => _database;

    public IMongoCollection<ExpedienteClinicoDoc> Expedientes =>
        _database.GetCollection<ExpedienteClinicoDoc>(_settings.ExpedientesCollection);

    public IMongoCollection<AuditoriaLogMongo> AuditoriaLogs =>
        _database.GetCollection<AuditoriaLogMongo>(_settings.AuditoriaCollection);

    public IMongoCollection<UsuarioAuthMongo> UsuariosAuth =>
        _database.GetCollection<UsuarioAuthMongo>(_settings.UsuariosAuthCollection);

    public IMongoCollection<SesionFailoverMongo> SesionesFailover =>
        _database.GetCollection<SesionFailoverMongo>(_settings.SesionesFailoverCollection);

    public async Task<ConnectionStatusDto> PingAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var command = new BsonDocument("ping", 1);
            await _database.RunCommandAsync<BsonDocument>(command, cancellationToken: ct);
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
