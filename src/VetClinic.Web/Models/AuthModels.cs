namespace VetClinic.Web.Models;

public sealed class UsuarioRecord
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Rol { get; set; } = string.Empty;
    public int? VeterinarioId { get; set; }
    public bool Activo { get; set; }
    public DateTime CreadoEn { get; set; }
    public string? VeterinarioNombre { get; set; }
    public string? VeterinarioCedula { get; set; }
}

public sealed class LoginRequest
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class LoginResponse
{
    public Guid SessionId { get; set; }
    public int UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Rol { get; set; } = string.Empty;
    public int? VeterinarioId { get; set; }
    public string NombreMostrar { get; set; } = string.Empty;
    public bool DebeCambiarPassword { get; set; }
}

public sealed class UserSessionContext
{
    public Guid SessionId { get; set; }
    public int UserId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Rol { get; set; } = string.Empty;
    public int? VeterinarioId { get; set; }
    public string NombreMostrar { get; set; } = string.Empty;
    public bool DebeCambiarPassword { get; set; }
}

public sealed class ActiveSessionDto
{
    public Guid Id { get; set; }
    public int UsuarioId { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Rol { get; set; } = string.Empty;
    public DateTime InicioSesion { get; set; }
    public DateTime UltimaActividad { get; set; }
    public bool Activa { get; set; }
}

public sealed class StaffUserDto
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Rol { get; set; } = string.Empty;
    public int? VeterinarioId { get; set; }
    public string? VeterinarioNombre { get; set; }
    public bool Activo { get; set; }
    public DateTime CreadoEn { get; set; }
}

public sealed class CreateUserRequest
{
    public string Email { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string Rol { get; set; } = string.Empty;
    public int? VeterinarioId { get; set; }
}

public sealed class UpdateUserRequest
{
    public string Email { get; set; } = string.Empty;
    public string? Password { get; set; }
    public string Rol { get; set; } = string.Empty;
    public int? VeterinarioId { get; set; }
    public bool Activo { get; set; } = true;
}

public sealed class ChangePasswordRequest
{
    public string PasswordActual { get; set; } = string.Empty;
    public string PasswordNueva { get; set; } = string.Empty;
}
