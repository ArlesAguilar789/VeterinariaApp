using Microsoft.EntityFrameworkCore;
using VeterinariaApp.Data;
using VeterinariaApp.Models;
using Microsoft.AspNetCore.Components.Authorization;
using VeterinariaApp.Services;

namespace VeterinariaApp
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                });

            // 1. Servicios obligatorios para que Blazor funcione dentro de MAUI
            builder.Services.AddMauiBlazorWebView();

#if DEBUG
            builder.Services.AddBlazorWebViewDeveloperTools();
#endif

            // 2. Registrar conexión a SQL Server
            builder.Services.AddDbContext<ClinicaDbContext>(options =>
            options.UseSqlServer("Server=localhost\\SQLEXPRESS;Database=Clinica-vet;Trusted_Connection=True;TrustServerCertificate=True;"), 
            ServiceLifetime.Transient);

            // 3. Registrar los servicios de bases de datos
            builder.Services.AddSingleton<MongoDbService>();
            builder.Services.AddScoped<SqlServerService>();
            
            // 4. Registrar servicios de autenticación y autorización
            builder.Services.AddAuthorizationCore();
            builder.Services.AddScoped<AuthenticationStateProvider, CustomAuthStateProvider>();

            return builder.Build();
        }
    }
}