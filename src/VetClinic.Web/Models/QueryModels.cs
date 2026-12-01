namespace VetClinic.Web.Models;

public sealed class VisualQueryRequest
{
    public string Dataset { get; set; } = "citas";
    public DateTime? FechaDesde { get; set; }
    public DateTime? FechaHasta { get; set; }
    public int? VeterinarioId { get; set; }
    public int? EspecieId { get; set; }
    public int? RazaId { get; set; }
    public string? Sexo { get; set; }
    public string? Estado { get; set; }
    public bool? MigradoNosql { get; set; }
    public string? MetodoPago { get; set; }
    public int? MedicamentoId { get; set; }
    public int? ServicioId { get; set; }
    public string? Texto { get; set; }
}

public sealed class QueryColumnDto
{
    public string Key { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Type { get; set; } = "text";
}

public sealed class VisualQueryResultDto
{
    public string Dataset { get; set; } = string.Empty;
    public string Engine { get; set; } = "PostgreSQL";
    public int Total { get; set; }
    public string? SummaryLabel { get; set; }
    public string? SummaryValue { get; set; }
    public List<QueryColumnDto> Columns { get; set; } = [];
    public List<Dictionary<string, object?>> Rows { get; set; } = [];
}

public sealed class QueryDatasetOptionDto
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Engine { get; set; } = "PostgreSQL";
}

public sealed class QueryMetadataDto
{
    public string Rol { get; set; } = string.Empty;
    public int? LockedVeterinarioId { get; set; }
    public List<QueryDatasetOptionDto> Datasets { get; set; } = [];
    public List<VeterinarioDto> Veterinarios { get; set; } = [];
    public List<EspecieDto> Especies { get; set; } = [];
    public List<RazaDto> Razas { get; set; } = [];
    public List<MedicamentoDto> Medicamentos { get; set; } = [];
    public List<ServicioDto> Servicios { get; set; } = [];
}
