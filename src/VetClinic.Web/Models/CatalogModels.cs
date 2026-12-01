namespace VetClinic.Web.Models;

public sealed class MedicamentoRequest
{
    public string Nombre { get; set; } = string.Empty;
    public string Presentacion { get; set; } = string.Empty;
    public int Stock { get; set; }
}

public sealed class ServicioRequest
{
    public string Nombre { get; set; } = string.Empty;
    public decimal PrecioBase { get; set; }
}

public sealed class VeterinarioRequest
{
    public string Nombre { get; set; } = string.Empty;
    public string Apellido { get; set; } = string.Empty;
    public string Cedula { get; set; } = string.Empty;
}

public sealed class EspecieRequest
{
    public string Nombre { get; set; } = string.Empty;
}

public sealed class RazaRequest
{
    public int EspecieId { get; set; }
    public string Nombre { get; set; } = string.Empty;
}

public sealed class AdminCatalogSnapshotDto
{
    public bool PostgresAvailable { get; set; } = true;
    public bool MongoAvailable { get; set; } = true;
    public List<MedicamentoDto> Medicamentos { get; set; } = [];
    public List<ServicioDto> Servicios { get; set; } = [];
    public List<VeterinarioDto> Veterinarios { get; set; } = [];
    public List<EspecieDto> Especies { get; set; } = [];
    public List<RazaDto> Razas { get; set; } = [];
    public List<MascotaDto> Mascotas { get; set; } = [];
    public List<ExpedienteClinicoDoc> Expedientes { get; set; } = [];
}
