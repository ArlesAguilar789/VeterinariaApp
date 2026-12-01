using Dapper;
using Microsoft.AspNetCore.Mvc;
using VetClinic.Web.Configuration;
using VetClinic.Web.Data;
using VetClinic.Web.Middleware;
using VetClinic.Web.Services;

DefaultTypeMap.MatchNamesWithUnderscores = true;

var builder = WebApplication.CreateBuilder(args);

if (args.Contains("--encrypt-config", StringComparer.OrdinalIgnoreCase))
{
    var key = Environment.GetEnvironmentVariable("VETCLINIC_SECRET_KEY");
    if (string.IsNullOrWhiteSpace(key))
    {
        Console.Error.WriteLine("Error: defina la variable de entorno VETCLINIC_SECRET_KEY antes de ejecutar --encrypt-config.");
        Environment.Exit(1);
    }

    var sourcePath = Path.Combine(builder.Environment.ContentRootPath, "appsettings.Development.json");
    var targetPath = Path.Combine(builder.Environment.ContentRootPath, EncryptedConfigLoader.EncryptedFileName);
    EncryptedConfigLoader.EncryptFile(sourcePath, targetPath, key);
    Console.WriteLine($"Archivo cifrado generado correctamente en: {targetPath}");
    return;
}

var secretKey = Environment.GetEnvironmentVariable("VETCLINIC_SECRET_KEY");
if (!string.IsNullOrWhiteSpace(secretKey) &&
    EncryptedConfigLoader.ResolveEncryptedPath(builder.Environment.ContentRootPath) is not null)
{
    try
    {
        EncryptedConfigLoader.LoadIntoConfiguration(builder.Configuration, builder.Environment.ContentRootPath, secretKey);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Error de configuración cifrada: {ex.Message}");
        Environment.Exit(1);
    }
}

var pgConn = builder.Configuration.GetConnectionString("SupabasePostgres") ?? string.Empty;
var mongoConn = builder.Configuration.GetConnectionString("MongoAtlas") ?? string.Empty;
if (string.IsNullOrWhiteSpace(pgConn) || pgConn.Contains("<PASSWORD>", StringComparison.Ordinal) ||
    string.IsNullOrWhiteSpace(mongoConn) || mongoConn.Contains("<PASSWORD>", StringComparison.Ordinal))
{
    Console.Error.WriteLine("No hay credenciales válidas cargadas. Defina VETCLINIC_SECRET_KEY para descifrar appsettings.enc o cree appsettings.Development.json.");
    Environment.Exit(1);
}

builder.Services.Configure<MongoDatabaseSettings>(
    builder.Configuration.GetSection(MongoDatabaseSettings.SectionName));

builder.Services.AddSingleton<PostgresConnectionFactory>();
builder.Services.AddSingleton<MongoContext>();
builder.Services.AddSingleton<DatabaseInitializer>();

builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<ReceptionService>();
builder.Services.AddScoped<DoctorService>();
builder.Services.AddScoped<MonitorService>();
builder.Services.AddScoped<MigrationService>();
builder.Services.AddScoped<BackupService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<QueryService>();
builder.Services.AddHostedService<SessionCleanupBackgroundService>();

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = _ =>
        new BadRequestObjectResult(new { error = "Parámetros inválidos en la solicitud." }));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    try
    {
        await initializer.InitializeAsync();
    }
    catch (Exception ex)
    {
        app.Logger.LogWarning(ex, "Inicialización de bases de datos completada con advertencias.");
    }
}

app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
        ctx.Context.Response.Headers.Pragma = "no-cache";
        ctx.Context.Response.Headers.Expires = "0";
    }
});
app.UseMiddleware<SessionAuthMiddleware>();
app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
