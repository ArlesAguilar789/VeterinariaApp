using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace VetClinic.Web.Models;

public sealed class ExpedienteClinicoDoc
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("cita_sql_id")]
    public int CitaSqlId { get; set; }

    [BsonElement("fecha_consulta")]
    public DateTime FechaConsulta { get; set; }

    [BsonElement("fecha_migracion")]
    public DateTime FechaMigracion { get; set; }

    [BsonElement("mascota")]
    public MascotaMongo Mascota { get; set; } = new();

    [BsonElement("dueno")]
    public DuenoMongo Dueno { get; set; } = new();

    [BsonElement("veterinario")]
    public VeterinarioMongo Veterinario { get; set; } = new();

    [BsonElement("motivo_consulta")]
    public string MotivoConsulta { get; set; } = string.Empty;

    [BsonElement("diagnostico")]
    public string Diagnostico { get; set; } = string.Empty;

    [BsonElement("notas_clinicas")]
    public string NotasClinicas { get; set; } = string.Empty;

    [BsonElement("recetas")]
    public List<RecetaMongo> Recetas { get; set; } = [];

    [BsonElement("servicios_aplicados")]
    public List<ServicioMongo> ServiciosAplicados { get; set; } = [];
}

public sealed class MascotaMongo
{
    [BsonElement("sql_id")]
    public int SqlId { get; set; }

    [BsonElement("nombre")]
    public string Nombre { get; set; } = string.Empty;

    [BsonElement("especie")]
    public string Especie { get; set; } = string.Empty;

    [BsonElement("raza")]
    public string Raza { get; set; } = string.Empty;

    [BsonElement("sexo")]
    public string Sexo { get; set; } = string.Empty;
}

public sealed class DuenoMongo
{
    [BsonElement("sql_id")]
    public int SqlId { get; set; }

    [BsonElement("nombre_completo")]
    public string NombreCompleto { get; set; } = string.Empty;

    [BsonElement("telefono")]
    public string Telefono { get; set; } = string.Empty;
}

public sealed class VeterinarioMongo
{
    [BsonElement("sql_id")]
    public int SqlId { get; set; }

    [BsonElement("nombre_completo")]
    public string NombreCompleto { get; set; } = string.Empty;

    [BsonElement("cedula")]
    public string Cedula { get; set; } = string.Empty;
}

public sealed class RecetaMongo
{
    [BsonElement("medicamento")]
    public string Medicamento { get; set; } = string.Empty;

    [BsonElement("presentacion")]
    public string Presentacion { get; set; } = string.Empty;

    [BsonElement("dosis")]
    public string Dosis { get; set; } = string.Empty;
}

public sealed class ServicioMongo
{
    [BsonElement("nombre")]
    public string Nombre { get; set; } = string.Empty;

    [BsonElement("cantidad")]
    public int Cantidad { get; set; }

    [BsonElement("precio_base")]
    [BsonRepresentation(BsonType.Decimal128)]
    public decimal PrecioBase { get; set; }
}

public sealed class AuditoriaLogMongo
{
    [BsonId]
    [BsonRepresentation(BsonType.ObjectId)]
    public string? Id { get; set; }

    [BsonElement("fecha_hora")]
    public DateTime FechaHora { get; set; }

    [BsonElement("usuario_id")]
    public int? UsuarioId { get; set; }

    [BsonElement("rol")]
    public string? Rol { get; set; }

    [BsonElement("base_datos")]
    public string BaseDatos { get; set; } = string.Empty;

    [BsonElement("accion")]
    public string Accion { get; set; } = string.Empty;

    [BsonElement("detalle")]
    public string Detalle { get; set; } = string.Empty;
}
