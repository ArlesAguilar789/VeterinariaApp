using System.Collections.Concurrent;

namespace VetClinic.Web.Security;

/// <summary>
/// Protección del login en memoria (singleton):
/// - Bloqueo temporal de la cuenta tras <see cref="MaxFailures"/> intentos fallidos seguidos.
/// - Lista de usuarios que deben cambiar su contraseña antes de usar el sistema.
/// El límite por IP (5 intentos/minuto) se aplica aparte con el RateLimiter de ASP.NET (Program.cs).
/// </summary>
public sealed class LoginProtection
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    private sealed record FailureState(int Count, DateTime? LockedUntilUtc);

    private readonly ConcurrentDictionary<string, FailureState> _failures = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, byte> _mustChangePassword = new();

    public void EnsureNotLocked(string email)
    {
        if (_failures.TryGetValue(email, out var state) &&
            state.LockedUntilUtc is { } until && until > DateTime.UtcNow)
        {
            var minutes = Math.Max(1, (int)Math.Ceiling((until - DateTime.UtcNow).TotalMinutes));
            throw new UnauthorizedAccessException(
                $"Cuenta bloqueada temporalmente por {MaxFailures} intentos fallidos. Intente de nuevo en {minutes} min.");
        }
    }

    /// <summary>Registra un fallo y devuelve true si con este fallo la cuenta quedó bloqueada.</summary>
    public bool RegisterFailure(string email)
    {
        var updated = _failures.AddOrUpdate(
            email,
            _ => new FailureState(1, null),
            (_, old) =>
            {
                // Si el bloqueo anterior ya venció, se empieza a contar de nuevo.
                var count = old.LockedUntilUtc is { } u && u <= DateTime.UtcNow ? 1 : old.Count + 1;
                return new FailureState(count, count >= MaxFailures ? DateTime.UtcNow.Add(LockoutDuration) : null);
            });
        return updated.LockedUntilUtc is not null && updated.Count == MaxFailures;
    }

    public void RegisterSuccess(string email) => _failures.TryRemove(email, out _);

    public void RequirePasswordChange(int userId) => _mustChangePassword[userId] = 0;

    public void ClearPasswordChange(int userId) => _mustChangePassword.TryRemove(userId, out _);

    public bool MustChangePassword(int userId) => _mustChangePassword.ContainsKey(userId);
}
