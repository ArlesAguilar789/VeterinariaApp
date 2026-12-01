using Dapper;
using MongoDB.Driver;
using VetClinic.Web.Models;

namespace VetClinic.Web.Data;

public sealed class DatabaseInitializer
{
    private readonly PostgresConnectionFactory _pg;
    private readonly MongoContext _mongo;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(
        PostgresConnectionFactory pg,
        MongoContext mongo,
        IWebHostEnvironment env,
        ILogger<DatabaseInitializer> logger)
    {
        _pg = pg;
        _mongo = mongo;
        _env = env;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        bool pgReady = false;
        bool mongoReady = false;

        try
        {
            await EnsurePostgresSchemaAsync(ct);
            pgReady = true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "PostgreSQL no disponible al iniciar; la aplicación continuará en modo tolerante a fallos.");
            _pg.MarkDown(10);
        }

        try
        {
            await EnsureMongoCollectionsAndIndexesAsync(ct);
            mongoReady = true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "MongoDB Atlas no disponible al iniciar.");
        }

        if (pgReady)
        {
            try
            {
                await EnsureSeedDataAsync(ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "No se pudieron verificar los datos semilla en PostgreSQL.");
            }
        }

        if (pgReady && mongoReady)
        {
            await SyncUsersToMongoAsync(ct);
        }
        else if (mongoReady)
        {
            await EnsureEmergencyAdminInMongoAsync(ct);
        }
    }

    private async Task EnsurePostgresSchemaAsync(CancellationToken ct)
    {
        var sqlPath = ResolveSchemaPath();
        var schemaSql = await File.ReadAllTextAsync(sqlPath, ct);

        await using var conn = await _pg.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(schemaSql);
        _logger.LogInformation("Esquema PostgreSQL verificado correctamente.");
    }

    private string ResolveSchemaPath()
    {
        var candidates = new[]
        {
            Path.Combine(_env.ContentRootPath, "sql", "01_schema.sql"),
            Path.GetFullPath(Path.Combine(_env.ContentRootPath, "..", "..", "sql", "01_schema.sql"))
        };

        return candidates.FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("No se encontró sql/01_schema.sql.");
    }

    private async Task EnsureMongoCollectionsAndIndexesAsync(CancellationToken ct)
    {
        var existingCollections = await (await _mongo.Database.ListCollectionNamesAsync(cancellationToken: ct))
            .ToListAsync(ct);

        if (!existingCollections.Contains(_mongo.Expedientes.CollectionNamespace.CollectionName))
        {
            await _mongo.Database.CreateCollectionAsync(_mongo.Expedientes.CollectionNamespace.CollectionName, cancellationToken: ct);
        }

        if (!existingCollections.Contains(_mongo.AuditoriaLogs.CollectionNamespace.CollectionName))
        {
            await _mongo.Database.CreateCollectionAsync(_mongo.AuditoriaLogs.CollectionNamespace.CollectionName, cancellationToken: ct);
        }

        if (!existingCollections.Contains(_mongo.UsuariosAuth.CollectionNamespace.CollectionName))
        {
            await _mongo.Database.CreateCollectionAsync(_mongo.UsuariosAuth.CollectionNamespace.CollectionName, cancellationToken: ct);
        }

        if (!existingCollections.Contains(_mongo.SesionesFailover.CollectionNamespace.CollectionName))
        {
            await _mongo.Database.CreateCollectionAsync(_mongo.SesionesFailover.CollectionNamespace.CollectionName, cancellationToken: ct);
        }

        var expIndexes = new[]
        {
            new CreateIndexModel<ExpedienteClinicoDoc>(
                Builders<ExpedienteClinicoDoc>.IndexKeys.Ascending(x => x.CitaSqlId),
                new CreateIndexOptions { Unique = true, Name = "ux_expedientes_cita_sql_id" }),
            new CreateIndexModel<ExpedienteClinicoDoc>(
                Builders<ExpedienteClinicoDoc>.IndexKeys.Ascending("mascota.sql_id"),
                new CreateIndexOptions { Name = "ix_expedientes_mascota_sql_id" })
        };
        await _mongo.Expedientes.Indexes.CreateManyAsync(expIndexes, ct);

        var auditIndex = new CreateIndexModel<AuditoriaLogMongo>(
            Builders<AuditoriaLogMongo>.IndexKeys.Descending(x => x.FechaHora),
            new CreateIndexOptions { Name = "ix_auditoria_fecha_hora" });
        await _mongo.AuditoriaLogs.Indexes.CreateOneAsync(auditIndex, cancellationToken: ct);

        var authIndex = new CreateIndexModel<UsuarioAuthMongo>(
            Builders<UsuarioAuthMongo>.IndexKeys.Ascending(x => x.Email),
            new CreateIndexOptions { Unique = true, Name = "ux_usuarios_auth_email" });
        await _mongo.UsuariosAuth.Indexes.CreateOneAsync(authIndex, cancellationToken: ct);

        var sessionIndex = new CreateIndexModel<SesionFailoverMongo>(
            Builders<SesionFailoverMongo>.IndexKeys.Descending(x => x.UltimaActividad),
            new CreateIndexOptions { Name = "ix_sesiones_failover_actividad" });
        await _mongo.SesionesFailover.Indexes.CreateOneAsync(sessionIndex, cancellationToken: ct);

        _logger.LogInformation("Colecciones e índices de MongoDB Atlas verificados correctamente.");
    }

    private async Task SyncUsersToMongoAsync(CancellationToken ct)
    {
        try
        {
            await using var conn = await _pg.OpenFastConnectionAsync(ct);
            var users = (await conn.QueryAsync<UsuarioRecord>(
                @"SELECT u.id, u.email, u.password_hash, u.rol, u.veterinario_id, u.activo, u.creado_en,
                         TRIM(CONCAT(v.nombre, ' ', v.apellido)) AS VeterinarioNombre
                  FROM usuarios u
                  LEFT JOIN veterinarios v ON v.id = u.veterinario_id;")).ToList();

            var now = DateTime.UtcNow;
            foreach (var u in users)
            {
                var email = u.Email.Trim().ToLowerInvariant();
                var display = !string.IsNullOrWhiteSpace(u.VeterinarioNombre) ? u.VeterinarioNombre : email;
                var filter = Builders<UsuarioAuthMongo>.Filter.Eq(x => x.Email, email);
                var update = Builders<UsuarioAuthMongo>.Update
                    .Set(x => x.SqlId, u.Id)
                    .Set(x => x.Email, email)
                    .Set(x => x.PasswordHash, u.PasswordHash)
                    .Set(x => x.Rol, u.Rol)
                    .Set(x => x.VeterinarioId, u.VeterinarioId)
                    .Set(x => x.NombreMostrar, display)
                    .Set(x => x.Activo, u.Activo)
                    .Set(x => x.ActualizadoEn, now);

                await _mongo.UsuariosAuth.UpdateOneAsync(filter, update, new UpdateOptions { IsUpsert = true }, ct);
            }
            _logger.LogInformation("Réplica usuarios_auth sincronizada en MongoDB Atlas ({Count} usuarios).", users.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudo sincronizar usuarios_auth hacia MongoDB Atlas.");
        }
    }

    private async Task EnsureEmergencyAdminInMongoAsync(CancellationToken ct)
    {
        try
        {
            var count = await _mongo.UsuariosAuth.CountDocumentsAsync(FilterDefinition<UsuarioAuthMongo>.Empty, cancellationToken: ct);
            if (count > 0) return;

            var doc = new UsuarioAuthMongo
            {
                SqlId = 1,
                Email = "admin@vetclinic.local",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword("Admin123!"),
                Rol = "Admin",
                VeterinarioId = null,
                NombreMostrar = "admin@vetclinic.local",
                Activo = true,
                ActualizadoEn = DateTime.UtcNow
            };
            await _mongo.UsuariosAuth.InsertOneAsync(doc, cancellationToken: ct);
            _logger.LogWarning("Cuenta Admin base sembrada en MongoDB usuarios_auth para modo contingencia.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudo verificar usuarios_auth en MongoDB Atlas.");
        }
    }

    private async Task EnsureSeedDataAsync(CancellationToken ct)
    {
        await using var conn = await _pg.OpenConnectionAsync(ct);
        var userCount = await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM usuarios;");
        if (userCount > 0)
        {
            return;
        }

        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            // 1. Especies y Razas
            var perroId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO especies (nombre) VALUES ('Perro') ON CONFLICT (nombre) DO UPDATE SET nombre = EXCLUDED.nombre RETURNING id;", transaction: tx);
            var gatoId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO especies (nombre) VALUES ('Gato') ON CONFLICT (nombre) DO UPDATE SET nombre = EXCLUDED.nombre RETURNING id;", transaction: tx);
            var aveId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO especies (nombre) VALUES ('Ave') ON CONFLICT (nombre) DO UPDATE SET nombre = EXCLUDED.nombre RETURNING id;", transaction: tx);
            var conejoId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO especies (nombre) VALUES ('Conejo') ON CONFLICT (nombre) DO UPDATE SET nombre = EXCLUDED.nombre RETURNING id;", transaction: tx);

            var razaGolden = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO razas (especie_id, nombre) VALUES (@EspecieId, 'Golden Retriever') RETURNING id;", new { EspecieId = perroId }, tx);
            var razaMestizo = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO razas (especie_id, nombre) VALUES (@EspecieId, 'Mestizo') RETURNING id;", new { EspecieId = perroId }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO razas (especie_id, nombre) VALUES (@EspecieId, 'Labrador'), (@EspecieId, 'Pastor Alemán'), (@EspecieId, 'Chihuahua');",
                new { EspecieId = perroId }, tx);

            var razaSiames = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO razas (especie_id, nombre) VALUES (@EspecieId, 'Siamés') RETURNING id;", new { EspecieId = gatoId }, tx);
            var razaEuropeo = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO razas (especie_id, nombre) VALUES (@EspecieId, 'Europeo Común') RETURNING id;", new { EspecieId = gatoId }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO razas (especie_id, nombre) VALUES (@EspecieId, 'Persa');", new { EspecieId = gatoId }, tx);

            await conn.ExecuteAsync(
                "INSERT INTO razas (especie_id, nombre) VALUES (@AveId, 'Periquito'), (@AveId, 'Ninfa'), (@ConejoId, 'Cabeza de León');",
                new { AveId = aveId, ConejoId = conejoId }, tx);

            // 2. Especialidades y Veterinarios
            var espGeneral = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO especialidades (nombre) VALUES ('Medicina General') ON CONFLICT (nombre) DO UPDATE SET nombre = EXCLUDED.nombre RETURNING id;", transaction: tx);
            var espCirugia = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO especialidades (nombre) VALUES ('Cirugía Veterinaria') ON CONFLICT (nombre) DO UPDATE SET nombre = EXCLUDED.nombre RETURNING id;", transaction: tx);
            var espPrev = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO especialidades (nombre) VALUES ('Vacunación y Prevención') ON CONFLICT (nombre) DO UPDATE SET nombre = EXCLUDED.nombre RETURNING id;", transaction: tx);

            var vetSofiaId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO veterinarios (nombre, apellido, cedula) VALUES ('Dra. Sofía', 'Martínez', 'VET-98231') RETURNING id;", transaction: tx);
            var vetAlejandroId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO veterinarios (nombre, apellido, cedula) VALUES ('Dr. Alejandro', 'Ruiz', 'VET-74105') RETURNING id;", transaction: tx);

            await conn.ExecuteAsync(
                "INSERT INTO veterinario_especialidad (veterinario_id, especialidad_id) VALUES (@V1, @E1), (@V1, @E3), (@V2, @E2), (@V2, @E1);",
                new { V1 = vetSofiaId, V2 = vetAlejandroId, E1 = espGeneral, E2 = espCirugia, E3 = espPrev }, tx);

            // 3. Usuarios internos
            var adminPass = BCrypt.Net.BCrypt.HashPassword("Admin123!");
            var recepPass = BCrypt.Net.BCrypt.HashPassword("Recep123!");
            var docPass = BCrypt.Net.BCrypt.HashPassword("Doctor123!");

            var adminUserId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO usuarios (email, password_hash, rol, veterinario_id, activo) VALUES ('admin@vetclinic.local', @Hash, 'Admin', NULL, TRUE) RETURNING id;",
                new { Hash = adminPass }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO usuarios (email, password_hash, rol, veterinario_id, activo) VALUES ('recepcion@vetclinic.local', @Hash, 'Recepcionista', NULL, TRUE);",
                new { Hash = recepPass }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO usuarios (email, password_hash, rol, veterinario_id, activo) VALUES ('sofia.martinez@vetclinic.local', @Hash, 'Doctor', @VetId, TRUE);",
                new { Hash = docPass, VetId = vetSofiaId }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO usuarios (email, password_hash, rol, veterinario_id, activo) VALUES ('alejandro.ruiz@vetclinic.local', @Hash, 'Doctor', @VetId, TRUE);",
                new { Hash = docPass, VetId = vetAlejandroId }, tx);

            // 4. Medicamentos y Servicios
            var medDespId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO medicamentos (nombre, presentacion, stock) VALUES ('Desparasitante Interno', 'Tableta 10mg', 45) RETURNING id;", transaction: tx);
            var medAmoxId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO medicamentos (nombre, presentacion, stock) VALUES ('Amoxicilina Veterinaria', 'Suspensión 250mg/5ml', 24) RETURNING id;", transaction: tx);
            await conn.ExecuteAsync(
                @"INSERT INTO medicamentos (nombre, presentacion, stock) VALUES
                  ('Meloxicam', 'Gotas orales 1.5mg/ml', 30),
                  ('Vacuna Polivalente Canina', 'Ampolleta 1ml', 18),
                  ('Vacuna Triple Felina', 'Ampolleta 1ml', 15),
                  ('Limpiador Ótico Clorhexidina', 'Frasco 120ml', 20);", transaction: tx);

            var srvConsultaId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO servicios (nombre, precio_base) VALUES ('Consulta General', 450.00) RETURNING id;", transaction: tx);
            var srvVacunaId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO servicios (nombre, precio_base) VALUES ('Vacunación Anual', 380.00) RETURNING id;", transaction: tx);
            await conn.ExecuteAsync(
                @"INSERT INTO servicios (nombre, precio_base) VALUES
                  ('Desparasitación', 220.00),
                  ('Limpieza Dental', 1250.00),
                  ('Curación y Sutura Menor', 850.00),
                  ('Biometría Hemática', 520.00);", transaction: tx);

            // 5. Dueños y Mascotas
            var duenoCarlosId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO duenos (nombre, apellido, telefono, email) VALUES ('Carlos', 'Ramírez', '4431234567', 'carlos.ramirez@correo.local') RETURNING id;", transaction: tx);
            var duenoMarianaId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO duenos (nombre, apellido, telefono, email) VALUES ('Mariana', 'López', '4432981140', 'mariana.lopez@correo.local') RETURNING id;", transaction: tx);
            var duenoJorgeId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO duenos (nombre, apellido, telefono, email) VALUES ('Jorge', 'Mendoza', '4435107782', 'jorge.mendoza@correo.local') RETURNING id;", transaction: tx);

            var mascotaMaxId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO mascotas (dueno_id, raza_id, nombre, fecha_nacimiento, sexo) VALUES (@DuenoId, @RazaId, 'Max', '2022-04-12', 'Macho') RETURNING id;",
                new { DuenoId = duenoCarlosId, RazaId = razaGolden }, tx);
            var mascotaLunaId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO mascotas (dueno_id, raza_id, nombre, fecha_nacimiento, sexo) VALUES (@DuenoId, @RazaId, 'Luna', '2023-08-05', 'Hembra') RETURNING id;",
                new { DuenoId = duenoCarlosId, RazaId = razaSiames }, tx);
            var mascotaRockyId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO mascotas (dueno_id, raza_id, nombre, fecha_nacimiento, sexo) VALUES (@DuenoId, @RazaId, 'Rocky', '2021-11-20', 'Macho') RETURNING id;",
                new { DuenoId = duenoMarianaId, RazaId = razaMestizo }, tx);
            var mascotaNalaId = await conn.ExecuteScalarAsync<int>(
                "INSERT INTO mascotas (dueno_id, raza_id, nombre, fecha_nacimiento, sexo) VALUES (@DuenoId, @RazaId, 'Nala', '2024-02-14', 'Hembra') RETURNING id;",
                new { DuenoId = duenoJorgeId, RazaId = razaEuropeo }, tx);

            // 6. Citas iniciales (1 histórica ya migrada a MongoDB, 1 finalizada pendiente de migrar, 3 de agenda actual)
            var now = DateTime.UtcNow;
            var fechaHist = now.AddDays(-30);
            var citaHistId = await conn.ExecuteScalarAsync<int>(
                @"INSERT INTO citas (mascota_id, veterinario_id, fecha_hora, motivo, estado, diagnostico, notas_clinicas, migrado_nosql)
                  VALUES (@MascotaId, @VetId, @Fecha, 'Revisión anual y vacunación', 'Finalizada',
                          'Paciente sano, peso óptimo.', 'Sin alergias reportadas. Próximo refuerzo en 12 meses.', TRUE)
                  RETURNING id;",
                new { MascotaId = mascotaMaxId, VetId = vetSofiaId, Fecha = fechaHist }, tx);

            await conn.ExecuteAsync(
                "INSERT INTO recetas (cita_id, medicamento_id, dosis) VALUES (@CitaId, @MedId, '1 tableta cada 24h por 3 días');",
                new { CitaId = citaHistId, MedId = medDespId }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO cita_servicio (cita_id, servicio_id, cantidad) VALUES (@CitaId, @SrvId, 1);",
                new { CitaId = citaHistId, SrvId = srvConsultaId }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO pagos (cita_id, usuario_id, monto_total, metodo_pago, fecha_hora) VALUES (@CitaId, @UserId, 450.00, 'Tarjeta', @Fecha);",
                new { CitaId = citaHistId, UserId = adminUserId, Fecha = fechaHist }, tx);

            // Cita finalizada hoy pendiente de migrar (para demostrar el módulo Migración SQL -> NoSQL)
            var citaPendienteMigrarId = await conn.ExecuteScalarAsync<int>(
                @"INSERT INTO citas (mascota_id, veterinario_id, fecha_hora, motivo, estado, diagnostico, notas_clinicas, migrado_nosql)
                  VALUES (@MascotaId, @VetId, @Fecha, 'Otitis leve y revisión de refuerzo', 'Finalizada',
                          'Inflamación moderada en oído derecho sin perforación timpánica.',
                          'Limpieza ótica aplicada en consultorio. Revisión de control en 7 días.', FALSE)
                  RETURNING id;",
                new { MascotaId = mascotaLunaId, VetId = vetSofiaId, Fecha = now.AddHours(-1) }, tx);

            await conn.ExecuteAsync(
                "INSERT INTO recetas (cita_id, medicamento_id, dosis) VALUES (@CitaId, @MedId, '2.5 ml cada 12h por 5 días');",
                new { CitaId = citaPendienteMigrarId, MedId = medAmoxId }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO cita_servicio (cita_id, servicio_id, cantidad) VALUES (@CitaId, @Srv1, 1), (@CitaId, @Srv2, 1);",
                new { CitaId = citaPendienteMigrarId, Srv1 = srvConsultaId, Srv2 = srvVacunaId }, tx);
            await conn.ExecuteAsync(
                "INSERT INTO pagos (cita_id, usuario_id, monto_total, metodo_pago, fecha_hora) VALUES (@CitaId, @UserId, 830.00, 'Efectivo', @Fecha);",
                new { CitaId = citaPendienteMigrarId, UserId = adminUserId, Fecha = now.AddMinutes(-45) }, tx);

            // Citas del día de hoy activas
            await conn.ExecuteAsync(
                @"INSERT INTO citas (mascota_id, veterinario_id, fecha_hora, motivo, estado, migrado_nosql) VALUES
                  (@MaxId, @SofiaId, @F1, 'Control de peso y seguimiento anual', 'En espera', FALSE),
                  (@RockyId, @AleId, @F2, 'Revisión dermatológica en extremidad trasera', 'En consulta', FALSE),
                  (@NalaId, @AleId, @F3, 'Valoración general y esquema de vacunación', 'En espera', FALSE);",
                new
                {
                    MaxId = mascotaMaxId,
                    RockyId = mascotaRockyId,
                    NalaId = mascotaNalaId,
                    SofiaId = vetSofiaId,
                    AleId = vetAlejandroId,
                    F1 = now.AddHours(1),
                    F2 = now.AddMinutes(30),
                    F3 = now.AddHours(2)
                }, tx);

            await conn.ExecuteAsync(
                @"INSERT INTO auditoria (usuario_id, rol, base_datos, accion, detalle)
                  VALUES (@UserId, 'Admin', 'Sistema', 'INSERT', 'Inicialización automática de catálogos y datos clínicos base.');",
                new { UserId = adminUserId }, tx);

            await tx.CommitAsync(ct);

            // Expediente histórico en MongoDB para Max
            var doc = new ExpedienteClinicoDoc
            {
                CitaSqlId = citaHistId,
                FechaConsulta = fechaHist,
                FechaMigracion = fechaHist.AddMinutes(45),
                Mascota = new MascotaMongo
                {
                    SqlId = mascotaMaxId,
                    Nombre = "Max",
                    Especie = "Perro",
                    Raza = "Golden Retriever",
                    Sexo = "Macho"
                },
                Dueno = new DuenoMongo
                {
                    SqlId = duenoCarlosId,
                    NombreCompleto = "Carlos Ramírez",
                    Telefono = "4431234567"
                },
                Veterinario = new VeterinarioMongo
                {
                    SqlId = vetSofiaId,
                    NombreCompleto = "Dra. Sofía Martínez",
                    Cedula = "VET-98231"
                },
                MotivoConsulta = "Revisión anual y vacunación",
                Diagnostico = "Paciente sano, peso óptimo.",
                NotasClinicas = "Sin alergias reportadas. Próximo refuerzo en 12 meses.",
                Recetas =
                [
                    new RecetaMongo
                    {
                        Medicamento = "Desparasitante Interno",
                        Presentacion = "Tableta 10mg",
                        Dosis = "1 tableta cada 24h por 3 días"
                    }
                ],
                ServiciosAplicados =
                [
                    new ServicioMongo
                    {
                        Nombre = "Consulta General",
                        Cantidad = 1,
                        PrecioBase = 450.00m
                    }
                ]
            };

            var existingMongo = await _mongo.Expedientes
                .Find(x => x.CitaSqlId == citaHistId)
                .FirstOrDefaultAsync(ct);

            if (existingMongo is null)
            {
                await _mongo.Expedientes.InsertOneAsync(doc, cancellationToken: ct);
            }

            _logger.LogInformation("Datos semilla inicializados correctamente en Supabase y MongoDB Atlas.");
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }
}
