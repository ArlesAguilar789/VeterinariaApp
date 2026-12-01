using MongoDB.Driver;
using MongoDB.Bson;

namespace VeterinariaApp.Data;

public class MongoDbService
{
    private readonly IMongoDatabase _database;

    public MongoDbService()
    {
        // Conexión a MongoDB local
        var client = new MongoClient("mongodb://localhost:27017/");
        
        // Ajustado a tu base de datos "IR"
        _database = client.GetDatabase("IR");
    }

    // Colección para el historial de Citas Médicas
    public IMongoCollection<BsonDocument> GetCitasCollection()
    {
        return _database.GetCollection<BsonDocument>("citas");
    }

    // Colección para el Historial de Evaluaciones Clínicas (Estadísticas reales)
    public IMongoCollection<BsonDocument> GetEstadisticasCollection()
    {
        return _database.GetCollection<BsonDocument>("estadisticas");
    }

    /* 
       ========================================================================
       NUEVA ESTRUCTURA PROFESIONAL DE ESTADÍSTICAS EN MONGODB
       ========================================================================
       Esta estructura permite guardar un registro histórico de cómo evoluciona 
       la mascota en cada consulta.
       
       {
           "_id": ObjectId("..."),
           "mascota_id": 1,               // ID de la mascota en SQL Server
           "veterinario_id": 2,           // Médico que evaluó
           "fecha_evaluacion": "2026-10-21T10:30:00Z",
           
           // MÉTRICAS VITALES Y FÍSICAS
           "peso_actual_kg": 14.5,
           "temperatura_c": 38.5,
           "frecuencia_cardiaca_bpm": 90,
           
           // EVALUACIÓN DE SISTEMAS
           "condicion_corporal": 5,       // Escala estándar de BCS (1-9) donde 5 es ideal
           "nivel_movilidad": "Normal",   // Rígido, Cojera, Normal, Ágil
           "reflejos_neurologicos": "Responde rápido", 
           "velocidad_reaccion": "Alta",
           
           // ESTADO GENERAL PERCIBIDO
           "nivel_energia": 8,            // Escala 1-10
           "estado_apetito": "Bueno",     // Malo, Regular, Bueno, Voraz
           "nivel_hidratacion": "Óptimo", // Deshidratado, Leve, Óptimo
           
           "notas_evolucion": "Reflejos normales. La mascota ha mejorado su movilidad."
       }
    */
}