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

    public MongoContext(IConfiguration configuration, IOptions<MongoDbOptions> options)
    {
        _settings = options.Value;
        var connectionString = configuration.GetConnectionString("MongoAtlas")
            ?? throw new InvalidOperationException("Falta la cadena de conexión MongoAtlas.");

        var clientSettings = MongoClientSettings.FromConnectionString(connectionString);
        clientSettings.ServerSelectionTimeout = TimeSpan.FromSeconds(10);
        clientSettings.ConnectTimeout = TimeSpan.FromSeconds(10);

        var client = new MongoClient(clientSettings);
        _database = client.GetDatabase(_settings.DatabaseName);
    }

    public IMongoDatabase Database => _database;

    public IMongoCollection<ExpedienteClinicoDoc> Expedientes =>
        _database.GetCollection<ExpedienteClinicoDoc>(_settings.ExpedientesCollection);

    public IMongoCollection<AuditoriaLogMongo> AuditoriaLogs =>
        _database.GetCollection<AuditoriaLogMongo>(_settings.AuditoriaCollection);

    public async Task<ConnectionStatusDto> PingAsync(CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var command = new BsonDocument("ping", 1);
            await _database.RunCommandAsync<BsonDocument>(command, cancellationToken: ct);
            sw.Stop();

            return new ConnectionStatusDto
            {
                Connected = true,
                LatencyMs = sw.ElapsedMilliseconds,
                Status = "Conectado",
                Message = $"MongoDB Atlas ({_settings.DatabaseName}) operativo",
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
                Message = "No fue posible establecer conexión con MongoDB Atlas",
                CheckedAtUtc = DateTime.UtcNow
            };
        }
    }
}
