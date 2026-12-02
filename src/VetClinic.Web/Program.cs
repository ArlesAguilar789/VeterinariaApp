using System.Threading.RateLimiting;
using Dapper;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using VetClinic.Web.Configuration;
using VetClinic.Web.Data;
using VetClinic.Web.Middleware;
using VetClinic.Web.Security;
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
builder.Services.AddSingleton<LoginProtection>();

// Límite de intentos por IP para login y cambio de contraseña (anti fuerza bruta): 5 por minuto.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (ctx, token) =>
    {
        ctx.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await ctx.HttpContext.Response.WriteAsync(
            "{\"error\":\"Demasiados intentos desde este equipo. Espere un minuto e intente de nuevo.\"}", token);
    };
    options.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});
builder.Services.AddSingleton<MongoContext>();
builder.Services.AddSingleton<DatabaseInitializer>();

builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<ReceptionService>();
builder.Services.AddScoped<DoctorService>();
builder.Services.AddScoped<MonitorService>();
builder.Services.AddScoped<MigrationService>();
builder.Services.AddScoped<BackupService>();
builder.Services.AddScoped<RestoreService>();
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

// Encabezados de seguridad del navegador (anti clickjacking, anti sniffing y CSP).
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    h["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com; " +
        "img-src 'self' data: blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

if (!app.Environment.IsDevelopment())
{
    // En la nube (producción): forzar HTTPS y recordar al navegador que solo use HTTPS.
    app.UseHsts();
    app.UseHttpsRedirection();
}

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
app.UseRateLimiter();
app.MapControllers();
app.MapFallbackToFile("index.html");

app.Run();
