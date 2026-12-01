using Microsoft.Data.SqlClient;

namespace VeterinariaApp.Data;

public class SqlServerService
{
    // Cadena de conexión usando Windows Authentication (Trusted_Connection)
    private readonly string _connectionString = "Server=localhost\\SQLEXPRESS;Database=clinica_vet;Trusted_Connection=True;TrustServerCertificate=True;";

    public SqlConnection GetConnection()
    {
        return new SqlConnection(_connectionString);
    }
}