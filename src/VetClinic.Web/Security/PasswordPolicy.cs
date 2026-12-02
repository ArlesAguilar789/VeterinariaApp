namespace VetClinic.Web.Security;

/// <summary>
/// Política de contraseñas: mínimo 8 caracteres con mayúscula, minúscula, número y símbolo,
/// y nunca una de las contraseñas de fábrica publicadas en el README.
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;

    // Contraseñas sembradas por DatabaseInitializer y publicadas en el README.
    private static readonly HashSet<string> FactoryDefaults = new(StringComparer.Ordinal)
    {
        "Admin123!", "Recep123!", "Doctor123!"
    };

    public static void Validate(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            throw new ArgumentException($"La contraseña debe tener al menos {MinLength} caracteres.");
        if (password.Length > 128)
            throw new ArgumentException("La contraseña no puede exceder 128 caracteres.");
        if (!password.Any(char.IsUpper) || !password.Any(char.IsLower) ||
            !password.Any(char.IsDigit) || password.All(char.IsLetterOrDigit))
            throw new ArgumentException("La contraseña debe incluir mayúscula, minúscula, número y símbolo.");
        if (FactoryDefaults.Contains(password))
            throw new ArgumentException("No se permite usar una contraseña de fábrica del sistema.");
    }

    /// <summary>True si la contraseña usada para entrar es de fábrica o no cumple la política (se obliga a cambiarla).</summary>
    public static bool RequiresChange(string password)
    {
        try
        {
            Validate(password);
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
