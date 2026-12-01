namespace VetClinic.Web.Models;

public sealed class EspecieDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
}

public sealed class RazaDto
{
    public int Id { get; set; }
    public int EspecieId { get; set; }
    public string EspecieNombre { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
}

public sealed class DuenoDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Apellido { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string NombreCompleto => $"{Nombre} {Apellido}".Trim();
}

public sealed class CreateDuenoRequest
{
    public string Nombre { get; set; } = string.Empty;
    public string Apellido { get; set; } = string.Empty;
    public string Telefono { get; set; } = string.Empty;
    public string? Email { get; set; }
}

public sealed class MascotaDto
{
    public int Id { get; set; }
    public int DuenoId { get; set; }
    public string DuenoNombre { get; set; } = string.Empty;
    public string DuenoTelefono { get; set; } = string.Empty;
    public int RazaId { get; set; }
    public string EspecieNombre { get; set; } = string.Empty;
    public string RazaNombre { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;
    public DateTime? FechaNacimiento { get; set; }
    public string Sexo { get; set; } = string.Empty;
}

public sealed class CreateMascotaRequest
{
    public int DuenoId { get; set; }
    public int RazaId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public DateTime? FechaNacimiento { get; set; }
    public string Sexo { get; set; } = "Macho";
}

public sealed class VeterinarioDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Apellido { get; set; } = string.Empty;
    public string Cedula { get; set; } = string.Empty;
    public string NombreCompleto => $"{Nombre} {Apellido}".Trim();
}

public sealed class MedicamentoDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public string Presentacion { get; set; } = string.Empty;
    public int Stock { get; set; }
}

public sealed class ServicioDto
{
    public int Id { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public decimal PrecioBase { get; set; }
}

public sealed class CitaAgendaDto
{
    public int Id { get; set; }
    public int MascotaId { get; set; }
    public string MascotaNombre { get; set; } = string.Empty;
    public string Especie { get; set; } = string.Empty;
    public string Raza { get; set; } = string.Empty;
    public string MascotaSexo { get; set; } = string.Empty;
    public int DuenoId { get; set; }
    public string DuenoNombre { get; set; } = string.Empty;
    public string DuenoTelefono { get; set; } = string.Empty;
    public int VeterinarioId { get; set; }
    public string VeterinarioNombre { get; set; } = string.Empty;
    public string VeterinarioCedula { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }
    public string Motivo { get; set; } = string.Empty;
    public string Estado { get; set; } = string.Empty;
    public string? Diagnostico { get; set; }
    public string? NotasClinicas { get; set; }
    public bool MigradoNosql { get; set; }
    public decimal TotalServicios { get; set; }
    public decimal TotalPagado { get; set; }
}

public sealed class CreateCitaRequest
{
    public int MascotaId { get; set; }
    public int VeterinarioId { get; set; }
    public DateTime FechaHora { get; set; }
    public string Motivo { get; set; } = string.Empty;
}

public sealed class UpdateCitaStatusRequest
{
    public string Estado { get; set; } = string.Empty;
}

public sealed class PagoRequest
{
    public int CitaId { get; set; }
    public decimal MontoTotal { get; set; }
    public string MetodoPago { get; set; } = "Efectivo";
}

public sealed class PagoDto
{
    public int Id { get; set; }
    public int CitaId { get; set; }
    public int UsuarioId { get; set; }
    public string UsuarioEmail { get; set; } = string.Empty;
    public decimal MontoTotal { get; set; }
    public string MetodoPago { get; set; } = string.Empty;
    public DateTime FechaHora { get; set; }
}

public sealed class RecetaDetalleDto
{
    public int Id { get; set; }
    public int MedicamentoId { get; set; }
    public string Medicamento { get; set; } = string.Empty;
    public string Presentacion { get; set; } = string.Empty;
    public string Dosis { get; set; } = string.Empty;
}

public sealed class CitaServicioDetalleDto
{
    public int Id { get; set; }
    public int ServicioId { get; set; }
    public string Nombre { get; set; } = string.Empty;
    public int Cantidad { get; set; }
    public decimal PrecioBase { get; set; }
}

public sealed class RecetaInput
{
    public int MedicamentoId { get; set; }
    public string Dosis { get; set; } = string.Empty;
}

public sealed class ServicioInput
{
    public int ServicioId { get; set; }
    public int Cantidad { get; set; } = 1;
}

public sealed class FinalizarCitaRequest
{
    public string Diagnostico { get; set; } = string.Empty;
    public string NotasClinicas { get; set; } = string.Empty;
    public List<RecetaInput> Recetas { get; set; } = [];
    public List<ServicioInput> Servicios { get; set; } = [];
}

public sealed class DoctorCitaDetalleDto
{
    public CitaAgendaDto Cita { get; set; } = new();
    public List<RecetaDetalleDto> Recetas { get; set; } = [];
    public List<CitaServicioDetalleDto> Servicios { get; set; } = [];
    public List<ExpedienteClinicoDoc> HistorialMongo { get; set; } = [];
    public bool MongoDisponible { get; set; } = true;
}
