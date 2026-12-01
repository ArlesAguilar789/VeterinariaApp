use veterinaria_db;

db.createCollection("expedientes_clinicos");
db.expedientes_clinicos.createIndex({ "cita_sql_id": 1 }, { unique: true });
db.expedientes_clinicos.createIndex({ "mascota.sql_id": 1 });

db.createCollection("auditoria_logs");
db.auditoria_logs.createIndex({ "fecha_hora": -1 });
