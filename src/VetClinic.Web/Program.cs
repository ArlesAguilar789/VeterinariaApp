using Dapper;
using Microsoft.AspNetCore.Mvc;
using VetClinic.Web.Configuration;
using VetClinic.Web.Data;
using VetClinic.Web.Middleware;
using VetClinic.Web.Services;

DefaultTypeMap.MatchNamesWithUnderscores = true;

var builder = WebApplication.CreateBuilder(args);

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
    await initializer.InitializeAsync();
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
