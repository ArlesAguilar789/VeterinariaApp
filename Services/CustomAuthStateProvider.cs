using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;

namespace VeterinariaApp.Services
{
    public class CustomAuthStateProvider : AuthenticationStateProvider
    {
        // En los siguientes pasos inyectaremos SqlServerService y MongoDbService aquí
        // para validar la existencia del usuario y registrar la sesión única.

        public override async Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            // Por defecto, iniciamos como usuario anónimo (sin sesión)
            var identity = new ClaimsIdentity();
            var user = new ClaimsPrincipal(identity);
            return await Task.FromResult(new AuthenticationState(user));
        }

        public void MarcarUsuarioComoAutenticado(string email, string rol)
        {
            var claims = new[] 
            {
                new Claim(ClaimTypes.Name, email),
                new Claim(ClaimTypes.Role, rol)
                // Aquí añadiremos el ID del dispositivo más adelante para el control de sesiones
            };

            var identity = new ClaimsIdentity(claims, "CustomAuth");
            var user = new ClaimsPrincipal(identity);

            NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(user)));
        }

        public void MarcarUsuarioComoDesconectado()
        {
            var identity = new ClaimsIdentity();
            var user = new ClaimsPrincipal(identity);
            NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(user)));
        }
    }
}