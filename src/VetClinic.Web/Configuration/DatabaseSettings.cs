namespace VetClinic.Web.Configuration;

public sealed class MongoDatabaseSettings
{
    public const string SectionName = "MongoDatabase";
    public string DatabaseName { get; set; } = "veterinaria_db";
    public string ExpedientesCollection { get; set; } = "expedientes_clinicos";
    public string AuditoriaCollection { get; set; } = "auditoria_logs";
    public string UsuariosAuthCollection { get; set; } = "usuarios_auth";
    public string SesionesFailoverCollection { get; set; } = "sesiones_failover";
}
