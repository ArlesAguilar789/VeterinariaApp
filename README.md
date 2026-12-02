# Sistema Interno de Gestión para Clínica Veterinaria (.NET 10 · Arquitectura Híbrida)

Sistema web interno para operación clínica, recepción y administración DBA construido en **.NET 10 (ASP.NET Core)** con persistencia híbrida en la nube: **Supabase (PostgreSQL)** para la operación relacional transaccional y **MongoDB Atlas** para expedientes clínicos históricos y réplica de bitácora.

> **Sistema 100% interno:** no existe portal ni registro público para clientes. Los dueños se administran únicamente como entidades clínicas en PostgreSQL (`duenos`).

---

## Arquitectura del Sistema

```mermaid
flowchart LR
    UI["SPA Clínica Responsiva<br/>(HTML5 / CSS3 / ES Modules)"] -->|"HTTP + Header X-Session-Id"| MW["Middlewares .NET 10<br/>(GlobalException + SessionAuth)"]
    MW --> CTRL["Controladores API<br/>(Auth · Reception · Doctor · Admin)"]
    CTRL --> SVC["Capa de Servicios<br/>(Dapper + Npgsql / MongoDB.Driver)"]
    SVC -->|"Transacciones, Agenda, Pagos,<br/>Sesiones y Auditoría"| PG["Supabase PostgreSQL<br/>(Session Pooler IPv4 :5432)"]
    SVC -->|"Expedientes Clínicos y Logs<br/>(veterinaria_db)"| MG["MongoDB Atlas<br/>(expedientes_clinicos / auditoria_logs)"]
```

### Flujo de Consolidación SQL → NoSQL

```mermaid
flowchart TD
    A["Recepción programa cita<br/>(PostgreSQL: En espera)"] --> B["Recepción pasa paciente<br/>(En consulta)"]
    B --> C["Doctor consulta historial previo<br/>(MongoDB: expedientes_clinicos)"]
    C --> D["Doctor registra diagnóstico, recetas y servicios<br/>(PostgreSQL: Finalizada, migrado_nosql = false)"]
    D --> E["Admin DBA ejecuta Migración SQL -> NoSQL<br/>(Ensambla documento único por cita_sql_id)"]
    E --> F["MongoDB Atlas recibe expediente inmutable<br/>y PostgreSQL marca migrado_nosql = true"]
```

---

## ¿Por qué se diseñó de este modo? (Decisiones de Arquitectura)

### 1. Arquitectura Híbrida: Supabase PostgreSQL + MongoDB Atlas
- **PostgreSQL para la operación diaria y control de acceso:** catálogos (`especies`, `razas`, `veterinarios`, `medicamentos`, `servicios`), validaciones estrictas de integridad referencial (`FOREIGN KEY`, `CHECK`), prevención de empalmes de horario con cálculo exacto de intervalos, control transaccional de pagos, sesiones activas y auditoría estructurada.
- **MongoDB Atlas para expedientes clínicos (`expedientes_clinicos`):** cuando una consulta finaliza y se consolida, toda la información clínica (mascota, dueño, veterinario, motivo, diagnóstico, notas, recetas y precios históricos de servicios aplicados) queda encapsulada en un único documento JSON. Esto evita ejecutar múltiples `JOIN` sobre tablas relacionales al consultar el historial médico de una mascota y conserva una fotografía inmutable del expediente aunque los precios o catálogos cambien en el futuro.

### 2. Migración Explícita SQL → NoSQL (`migrado_nosql`) en lugar de Escritura Dual Automática
- En lugar de insertar en MongoDB en el mismo instante en que el doctor guarda la consulta, el sistema separa la operación clínica (`estado = 'Finalizada'`, `migrado_nosql = FALSE`) de la consolidación documental ejecutada desde el panel DBA.
- **Ventajas:** permite al doctor corregir notas o recetas mientras la cita no ha sido archivada; garantiza idempotencia mediante un índice único en `cita_sql_id` en MongoDB; previene duplicados ante caídas de red y registra explícitamente el evento `MIGRACION` en la tabla `auditoria`.

### 3. `Npgsql` + `Dapper` en .NET 10 en lugar de EF Core
- **Rendimiento y control SQL directo:** Dapper permite escribir consultas SQL explícitas y parametrizadas para métricas del monitor DBA, validación anti-empalmes (`ABS(EXTRACT(EPOCH ...)) < 1800`), exportación masiva de tablas a JSON para respaldos `.zip` y lectura rápida de auditoría sin la sobrecarga de `ChangeTracker` ni abstracciones opacas.
- **Resolución de filtros dinámicos en PostgreSQL:** las consultas con filtros opcionales (`AuditService`, `ReceptionService`) construyen dinámicamente la cláusula `WHERE` mediante `DynamicParameters`, evitando el error `42P08` de PostgreSQL ante parámetros `NULL` sin tipo inferido.

### 4. Conectividad IPv4 con Supabase mediante Session Pooler
- El host directo de Supabase (`db.<project-id>.supabase.co`) resuelve únicamente a direcciones IPv6 (`AAAA`), lo cual falla en redes locales que solo enrutan IPv4.
- Por esta razón se utiliza el **Session Pooler IPv4** (`aws-0-us-east-2.pooler.supabase.com:5432` con usuario `postgres.<project-id>`), manteniendo compatibilidad total con `Npgsql`, SSL obligatorio, transacciones y consultas preparadas.

### 5. Sesiones Persistidas y Expiración en Servidor (`sesiones_activas`)
- Aunque un token JWT *stateless* es común en APIs públicas, en un sistema clínico interno se eligió validar un `UUID` de sesión (`X-Session-Id`) contra `sesiones_activas` en cada petición `/api/*`.
- **Motivo:** permite **revocación inmediata real** y **expiración garantizada en el servidor**. Si un Administrador ejecuta *"Forzar cierre de sesión"* (bloqueando el auto-cierre sobre su propia sesión actual), da de baja lógica a un usuario (`activo = false`), o transcurren más de **70 segundos** sin actividad ni *heartbeat* (`POST /api/auth/ping` emitido cada ~20 s mientras haya actividad de ratón/teclado en el navegador), `AuthService.ValidateSessionAsync` y `SessionCleanupBackgroundService` (cada 60 s) marcan `activa = FALSE` y registran `TIMEOUT` en `auditoria`.
- **Failover bidireccional y arranque tolerante a fallos:** si Supabase PostgreSQL se pausa o cae, `DatabaseInitializer` y `Program.cs` permiten iniciar la aplicación sin abortar y `PostgresConnectionFactory` aplica un *circuit-breaker* de 4 s; los usuarios sincronizados en `veterinaria_db.usuarios_auth` mantienen autenticación y sesiones en `sesiones_failover` sobre **MongoDB Atlas** mientras siguen operativos el **Monitor de Conexión**, **Control de Acceso y Sesiones** (consulta y cierre forzado), **Catálogos** (`expedientes_clinicos`), **Auditoría** (+ CSV), **Consultas** NoSQL y **Respaldos parciales `.zip`**. A la inversa, si **MongoDB Atlas** deja de responder, `MongoContext` aplica un *circuit-breaker* de 4 s y **Recepción**, **Doctor** (agenda, atención y finalización de citas con aviso no bloqueante de historial), **Catálogos SQL**, **Consultas SQL**, **Auditoría SQL** y **Respaldos `.zip` SQL** siguen operando sobre **PostgreSQL**.
- **Separación `401` vs `403`:** una sesión ausente o expirada responde `401 Unauthorized` y redirige al login; una falta de permisos por rol o pertenencia de cita lanza `ForbiddenAccessException` (`403 Forbidden`) mostrando alerta sin expulsar al usuario.

### 6. Interfaz Clínica Responsiva (PC y Celular) sin Estética Genérica
- **Diseño adaptable sin dependencias Node/npm:** construida en HTML5, CSS3 con variables y módulos ES6 servidos directamente por Kestrel desde `wwwroot/`.
  - **Escritorio (`>= 1024px`):** barra lateral izquierda fija (`248px`), barra superior delgada con rol y cierre de sesión, cuadrículas de 2 a 4 columnas y vista dividida en la bandeja del doctor.
  - **Celular y Tablet (`< 1024px`):** la barra lateral se transforma en un *drawer* deslizable activado desde la barra superior, los formularios pasan a 1 columna y las tablas se encapsulan en contenedores `.table-wrap` con desplazamiento horizontal controlado para evitar desbordamientos del viewport.
- **Disciplina UI/UX clínica:** paleta sobria (`#F8FAFC`, `#FFFFFF`, borde `#E2E8F0`, texto `#0F172A` / `#475569` y acento único Teal clínico `#0D9488`), tipografía `Inter`, cero emojis (solo SVG monocromáticos), cero gradientes llamativos y cero texto de relleno.

### 7. Protecciones contra Errores de Usuario ("Capa 8")
- **Inactividad automática (60 segundos):** escucha eventos de ratón, teclado, toque y desplazamiento; a los 50 segundos muestra un modal con cuenta regresiva de 10 segundos (*"Sesión por expirar"*) y botón *"Continuar"*; si llega a 0, llama a `/api/auth/timeout`, registra `TIMEOUT` en auditoría y redirige al login.
- **Doble confirmación:** modal obligatorio antes de desactivar usuarios, eliminar registros, forzar cierres de sesión o migrar citas a MongoDB.
- **Bloqueo contra doble clic:** utilidad `withLock` que deshabilita botones asíncronos mostrando *"Procesando..."* hasta concluir la petición.
- **Aislamiento de excepciones:** `GlobalExceptionMiddleware` captura `NpgsqlException`, `PostgresException`, `MongoException`, errores de validación (`InvalidModelStateResponseFactory`) y reglas de negocio, respondiendo mensajes claros en español sin exponer *stack traces* ni detalles sensibles.
- **Respaldos seguros sin contraseñas en texto claro:** el archivo `.zip` exportado por `BackupService` omite `password_hash` en `postgres/usuarios.json` (documentado en `manifest.json`), por lo que tras una restauración lógica es necesario restablecer contraseñas o implementar cifrado sobre el `.zip` si se requiere respaldo completo de credenciales.

### 8. Constructor Visual de Consultas Sin SQL (`QueryService`)
- En lugar de exponer un editor SQL abierto (riesgoso para usuarios no técnicos y vulnerable a errores), el módulo **Consultas** ofrece **accesos rápidos de 1 clic** y filtros visuales contextuales (fechas, doctor, especie, raza dependiente, sexo, estado, método de pago, medicamento, servicio y búsqueda por texto).
- Las restricciones de acceso se validan estrictamente en el servidor según el rol (`Admin`: 6 dominios, `Recepcionista`: 3, `Doctor`: 3 forzando `veterinario_id = sesión actual`) y todas las consultas se construyen con `DynamicParameters` en PostgreSQL y filtros tipados en MongoDB Atlas.

### 9. Endurecimiento de Seguridad (auditoría)
- **Anti fuerza bruta en login:** límite de **5 intentos por minuto por IP** (`RateLimiter` de ASP.NET, responde `429`) y **bloqueo temporal de 5 minutos** de la cuenta tras 5 intentos fallidos seguidos (`Security/LoginProtection.cs`).
- **Auditoría de intentos fallidos:** cada fallo se registra como `LOGIN_FALLIDO` (con IP) y cada bloqueo como `BLOQUEO_CUENTA`.
- **Sin enumeración de usuarios:** si el correo no existe se verifica igualmente un hash señuelo con BCrypt, de modo que el tiempo de respuesta no revela qué correos están registrados.
- **Política de contraseñas:** mínimo 8 caracteres con mayúscula, minúscula, número y símbolo; prohibidas las contraseñas de fábrica (`Security/PasswordPolicy.cs`).
- **Cambio obligatorio de contraseñas de fábrica o débiles:** quien inicia sesión con `Admin123!`, `Recep123!`, `Doctor123!` o una contraseña que no cumple la política debe cambiarla (`POST /api/auth/change-password`); mientras tanto el servidor responde `403 CAMBIO_PASSWORD_REQUERIDO` en el resto de la API.
- **Encabezados de seguridad:** `Content-Security-Policy`, `X-Frame-Options: DENY`, `X-Content-Type-Options: nosniff`, `Referrer-Policy` y `Permissions-Policy`; en producción además `HSTS` y redirección a HTTPS.
- **TLS verificado con Supabase (opcional):** si se define `Postgres__RootCertificatePath` con el certificado descargado de Supabase (*Project Settings → Database → SSL Configuration*), la conexión usa `SslMode=VerifyFull` en lugar de confiar en cualquier certificado.
- **Exportación CSV segura:** las celdas que empiezan con `=`, `+`, `-` o `@` se neutralizan para evitar *CSV injection* en Excel.

### 10. Restauración de Respaldos (`RestoreService`)
- Botón **Restaurar Backup** en el módulo *Respaldo* (doble confirmación) que recibe el `.zip` generado por el propio sistema (máx. 50 MB, lectura en memoria sin extraer a disco).
- **PostgreSQL:** reemplaza catálogos y operación clínica (especies, razas, dueños, mascotas, veterinarios, especialidades, medicamentos, servicios, citas, recetas, servicios aplicados y pagos) en **una sola transacción** (todo o nada) y reajusta las secuencias `SERIAL`.
- **Se conservan** usuarios, sesiones, `auditoria` e `historial_backups` (la bitácora nunca se borra). Los usuarios del respaldo que ya no existan se recrean **desactivados** con contraseña aleatoria, ya que el `.zip` no guarda `password_hash`; el Admin los reactiva asignándoles nueva contraseña.
- **MongoDB:** reemplaza `expedientes_clinicos`; `auditoria_logs` no se sobrescribe. La acción queda registrada como `RESTORE` en auditoría.

---

## Estructura del Proyecto

```text
Base2000/
├── .gitignore
├── README.md
├── VetClinic.slnx
├── sql/
│   ├── 01_schema.sql                  # Esquema relacional PostgreSQL (15 tablas)
│   ├── 02_seed.sql                    # Script SQL de referencia de catálogos
│   └── 03_mongo_init.js               # Colecciones e índices para MongoDB Atlas
└── src/
    └── VetClinic.Web/
        ├── VetClinic.Web.csproj       # .NET 10 + Npgsql, Dapper, MongoDB.Driver, BCrypt.Net-Next
        ├── Program.cs                 # Arranque Kestrel, DI, middlewares e inicialización DB
        ├── appsettings.json           # Plantilla sin credenciales
        ├── appsettings.enc            # Credenciales cifradas con AES-256-GCM (seguro para Git)
        ├── appsettings.Development.json # Credenciales locales (excluido en .gitignore)
        ├── Configuration/
        │   ├── DatabaseSettings.cs
        │   └── EncryptedConfigLoader.cs # Descifra appsettings.enc en memoria RAM con VETCLINIC_SECRET_KEY
        ├── Data/
        │   ├── PostgresConnectionFactory.cs
        │   ├── MongoContext.cs
        │   └── DatabaseInitializer.cs # Crea tablas, índices Mongo y datos semilla idempotentes
        ├── Models/
        │   ├── AuthModels.cs
        │   ├── ClinicModels.cs
        │   ├── AdminModels.cs
        │   ├── CatalogModels.cs
        │   ├── QueryModels.cs
        │   └── MongoModels.cs
        ├── Services/
        │   ├── AuditService.cs
        │   ├── AuthService.cs
        │   ├── ReceptionService.cs
        │   ├── DoctorService.cs
        │   ├── MonitorService.cs
        │   ├── MigrationService.cs
        │   ├── BackupService.cs
        │   ├── RestoreService.cs      # Restauración del respaldo .zip (PostgreSQL + MongoDB)
        │   ├── CatalogService.cs
        │   ├── QueryService.cs
        │   └── SessionCleanupBackgroundService.cs
        ├── Security/
        │   ├── LoginProtection.cs     # Bloqueo por intentos fallidos y cambio obligatorio de contraseña
        │   └── PasswordPolicy.cs      # Política de contraseñas seguras
        ├── Middleware/
        │   ├── ForbiddenAccessException.cs
        │   ├── GlobalExceptionMiddleware.cs
        │   └── SessionAuthMiddleware.cs
        ├── Controllers/
        │   ├── AuthController.cs
        │   ├── ReceptionController.cs
        │   ├── DoctorController.cs
        │   ├── AdminController.cs
        │   └── QueryController.cs
        └── wwwroot/
            ├── index.html
            ├── css/app.css
            └── js/
                ├── api.js
                ├── app.js
                ├── icons.js
                ├── inactivity.js
                ├── ui.js
                └── views/
                    ├── login.js
                    ├── reception.js
                    ├── doctor.js
                    ├── admin.js
                    └── queries.js
```

---

## Roles y Módulos

| Rol | Módulos y Capacidades |
| --- | --- |
| **Recepcionista** | Agenda del día con filtro por veterinario, validación anti-empalmes (`±30 min`), alta rápida de dueños y mascotas, cambio de estado (`En espera`, `En consulta`, `Cancelada`), registro de pagos (`Efectivo`, `Tarjeta`, `Transferencia`) y **Consultas** visuales sobre `Citas`, `Mascotas` y `Pagos` (+ CSV). |
| **Doctor** | Bandeja filtrada exclusivamente por su `veterinario_id`, consulta de historial clínico previo de la mascota en MongoDB Atlas (`expedientes_clinicos`), captura de diagnóstico, notas clínicas, recetas médicas y servicios aplicados (`Finalizada`), más **Consultas** visuales restringidas a sus propias `Citas`, `Recetas` y `Expedientes MongoDB` (+ CSV). |
| **Admin (DBA)** | 7 módulos en barra lateral: **Monitor de Conexión** (actualización automática cada 3 s en tiempo real con estado `Operativo` / `Inactivo`, latencia en ms y métricas SQL vs NoSQL), **Control de Acceso y Sesiones** (CRUD con baja lógica, bloqueo de auto-desactivación y cierre forzado de sesiones activas), **Catálogos y Tablas** (gestión de Medicamentos, Servicios, Especies/Razas, consulta de Veterinarios/Mascotas y visor de documentos MongoDB), **Consultas** globales en los 6 dominios SQL + NoSQL con exportación CSV, **Auditoría** (filtros y CSV), **Migración SQL -> NoSQL** y **Respaldo (Backup)** en archivo `.zip` completo (16 tablas PostgreSQL + 2 colecciones MongoDB + `manifest.json`). |

---

## Configuración y Ejecución

### 1. Requisitos previos
- [.NET 10 SDK](https://dotnet.microsoft.com/) (`10.0.x`)
- Proyecto en **Supabase (PostgreSQL)** y clúster en **MongoDB Atlas** (`veterinaria_db`)

### 2. Configurar credenciales (2 opciones)

**Opción A — Descifrar `appsettings.enc` en memoria (recomendada para colaboradores):**
El repositorio incluye `src/VetClinic.Web/appsettings.enc` cifrado con **AES-256-GCM + PBKDF2-SHA256** (200,000 iteraciones). Solo solicita la clave maestra al administrador del repositorio, defínela en `VETCLINIC_SECRET_KEY` y ejecuta la aplicación (las credenciales se descifran únicamente en memoria RAM sin escribir archivos planos en disco):

```powershell
$env:VETCLINIC_SECRET_KEY="clave-maestra-compartida"
dotnet run --project src/VetClinic.Web/VetClinic.Web.csproj --urls http://localhost:5080
```

> **Nota para MongoDB Atlas:** asegúrate de tener habilitada la IP del colaborador (o `0.0.0.0/0` para demos) en *Network Access* dentro de Atlas.

**Opción B — Usar tus propias bases de datos (`appsettings.Development.json`):**
Crea `src/VetClinic.Web/appsettings.Development.json` (archivo ignorado por `.gitignore` para evitar exponer secretos en GitHub):

```json
{
  "ConnectionStrings": {
    "SupabasePostgres": "Host=aws-0-us-east-2.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.<PROJECT_ID>;Password=<PASSWORD>;SSL Mode=Require;Trust Server Certificate=true;Timeout=15;Command Timeout=30;",
    "MongoAtlas": "mongodb+srv://<USER>:<PASSWORD>@<CLUSTER>.mongodb.net/?retryWrites=true&w=majority&appName=Veterinaria"
  },
  "MongoDatabase": {
    "DatabaseName": "veterinaria_db",
    "ExpedientesCollection": "expedientes_clinicos",
    "AuditoriaCollection": "auditoria_logs"
  }
}
```

Para regenerar `appsettings.enc` tras modificar tus credenciales locales:
```powershell
$env:VETCLINIC_SECRET_KEY="tu-nueva-clave-maestra"
dotnet run --project src/VetClinic.Web/VetClinic.Web.csproj -- --encrypt-config
```

### 3. Compilar y ejecutar
```bash
dotnet restore VetClinic.slnx
dotnet build VetClinic.slnx
dotnet run --project src/VetClinic.Web/VetClinic.Web.csproj --urls http://localhost:5080
```

Al iniciar por primera vez, `DatabaseInitializer` verifica de forma idempotente:
1. Las 15 tablas en Supabase (`sql/01_schema.sql`).
2. Las colecciones `expedientes_clinicos` (índice único en `cita_sql_id`, índice en `mascota.sql_id`) y `auditoria_logs` en MongoDB Atlas.
3. Datos iniciales y usuarios internos (con contraseñas cifradas con BCrypt).

### 4. Credenciales de prueba sembradas

| Rol | Correo electrónico | Contraseña |
| --- | --- | --- |
| **Admin** | `admin@vetclinic.local` | `Admin123!` |
| **Recepcionista** | `recepcion@vetclinic.local` | `Recep123!` |
| **Doctor (Dra. Sofía Martínez)** | `sofia.martinez@vetclinic.local` | `Doctor123!` |
| **Doctor (Dr. Alejandro Ruiz)** | `alejandro.ruiz@vetclinic.local` | `Doctor123!` |

> Al entrar con estas contraseñas de fábrica el sistema obliga a cambiarlas antes de continuar.

---

## Verificación y Pruebas Realizadas

- **Compilación `.NET 10`:** `dotnet build VetClinic.slnx` completado con `0` errores y `0` advertencias.
- **Pruebas end-to-end contra bases reales en la nube:**
  - Aislamiento estricto por rol (`401` ante acceso cruzado o credenciales inválidas).
  - Monitor de conexión en tiempo real (`Operativo`/`Inactivo` + latencia en ms hacia Supabase PostgreSQL y MongoDB Atlas, sondeo cada 3 s).
  - Gestión de catálogos (`Medicamentos`, `Servicios`, `Especies/Razas`, `Veterinarios`, `Mascotas` y documentos de `expedientes_clinicos` en MongoDB) con bloqueo `409 Conflict` al intentar eliminar registros en uso.
  - Constructor visual de **Consultas** sin SQL validado por rol (6 dominios en Admin, 3 en Recepcionista, 3 en Doctor aislados a su `veterinario_id`) + exportación CSV.
  - Alta de dueños/mascotas, creación de citas y rechazo `409 Conflict` ante empalmes de horario (`±30 min`).
  - Consulta de historial previo en MongoDB desde la bandeja del doctor y cierre clínico con recetas y servicios.
  - Migración SQL → NoSQL de citas finalizadas verificando la inserción en `expedientes_clinicos` y actualización `migrado_nosql = true`.
  - Baja lógica (`activo = false`), bloqueo de auto-desactivación del Admin, cierre forzado de sesión activa y cierre por inactividad (`TIMEOUT`).
  - Consulta de auditoría, exportación CSV y generación de respaldo `.zip` completo (19 archivos JSON + `manifest.json`) registrado en `historial_backups`.
- **Verificación visual responsiva en navegador:** validado en escritorio (`1440×900`) y móvil (`390×844`) confirmando cero errores de consola, drawer móvil funcional y contención de tablas sin desbordamiento horizontal.
