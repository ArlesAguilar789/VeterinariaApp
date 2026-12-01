-- ==========================================
-- 1. CATÁLOGOS Y MASCOTAS
-- ==========================================
CREATE TABLE IF NOT EXISTS especies (
    id SERIAL PRIMARY KEY,
    nombre VARCHAR(100) NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS razas (
    id SERIAL PRIMARY KEY,
    especie_id INT NOT NULL REFERENCES especies(id) ON DELETE RESTRICT,
    nombre VARCHAR(100) NOT NULL
);

CREATE TABLE IF NOT EXISTS duenos (
    id SERIAL PRIMARY KEY,
    nombre VARCHAR(100) NOT NULL,
    apellido VARCHAR(100) NOT NULL,
    telefono VARCHAR(20) NOT NULL,
    email VARCHAR(150) UNIQUE
);

CREATE TABLE IF NOT EXISTS mascotas (
    id SERIAL PRIMARY KEY,
    dueno_id INT NOT NULL REFERENCES duenos(id) ON DELETE CASCADE,
    raza_id INT NOT NULL REFERENCES razas(id) ON DELETE RESTRICT,
    nombre VARCHAR(100) NOT NULL,
    fecha_nacimiento DATE,
    sexo VARCHAR(15) CHECK (sexo IN ('Macho', 'Hembra'))
);

-- ==========================================
-- 2. PERSONAL, DOCTORES Y CONTROL DE ACCESO
-- ==========================================
CREATE TABLE IF NOT EXISTS veterinarios (
    id SERIAL PRIMARY KEY,
    nombre VARCHAR(100) NOT NULL,
    apellido VARCHAR(100) NOT NULL,
    cedula VARCHAR(50) NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS especialidades (
    id SERIAL PRIMARY KEY,
    nombre VARCHAR(100) NOT NULL UNIQUE
);

CREATE TABLE IF NOT EXISTS veterinario_especialidad (
    veterinario_id INT NOT NULL REFERENCES veterinarios(id) ON DELETE CASCADE,
    especialidad_id INT NOT NULL REFERENCES especialidades(id) ON DELETE CASCADE,
    PRIMARY KEY (veterinario_id, especialidad_id)
);

CREATE TABLE IF NOT EXISTS usuarios (
    id SERIAL PRIMARY KEY,
    email VARCHAR(150) NOT NULL UNIQUE,
    password_hash TEXT NOT NULL,
    rol VARCHAR(20) NOT NULL CHECK (rol IN ('Admin', 'Recepcionista', 'Doctor')),
    veterinario_id INT REFERENCES veterinarios(id) ON DELETE SET NULL,
    activo BOOLEAN NOT NULL DEFAULT TRUE,
    creado_en TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- ==========================================
-- 3. OPERACIÓN CLÍNICA (CITAS, SERVICIOS, RECETAS, PAGOS)
-- ==========================================
CREATE TABLE IF NOT EXISTS citas (
    id SERIAL PRIMARY KEY,
    mascota_id INT NOT NULL REFERENCES mascotas(id) ON DELETE RESTRICT,
    veterinario_id INT NOT NULL REFERENCES veterinarios(id) ON DELETE RESTRICT,
    fecha_hora TIMESTAMPTZ NOT NULL,
    motivo TEXT NOT NULL,
    estado VARCHAR(20) NOT NULL DEFAULT 'En espera'
        CHECK (estado IN ('En espera', 'En consulta', 'Finalizada', 'Cancelada')),
    diagnostico TEXT,
    notas_clinicas TEXT,
    migrado_nosql BOOLEAN NOT NULL DEFAULT FALSE
);

ALTER TABLE citas ADD COLUMN IF NOT EXISTS diagnostico TEXT;
ALTER TABLE citas ADD COLUMN IF NOT EXISTS notas_clinicas TEXT;

CREATE TABLE IF NOT EXISTS medicamentos (
    id SERIAL PRIMARY KEY,
    nombre VARCHAR(150) NOT NULL,
    presentacion VARCHAR(100) NOT NULL,
    stock INT NOT NULL DEFAULT 0 CHECK (stock >= 0)
);

CREATE TABLE IF NOT EXISTS recetas (
    id SERIAL PRIMARY KEY,
    cita_id INT NOT NULL REFERENCES citas(id) ON DELETE CASCADE,
    medicamento_id INT NOT NULL REFERENCES medicamentos(id) ON DELETE RESTRICT,
    dosis VARCHAR(150) NOT NULL
);

CREATE TABLE IF NOT EXISTS servicios (
    id SERIAL PRIMARY KEY,
    nombre VARCHAR(150) NOT NULL,
    precio_base NUMERIC(10, 2) NOT NULL CHECK (precio_base >= 0)
);

CREATE TABLE IF NOT EXISTS cita_servicio (
    id SERIAL PRIMARY KEY,
    cita_id INT NOT NULL REFERENCES citas(id) ON DELETE CASCADE,
    servicio_id INT NOT NULL REFERENCES servicios(id) ON DELETE RESTRICT,
    cantidad INT NOT NULL DEFAULT 1 CHECK (cantidad > 0)
);

CREATE TABLE IF NOT EXISTS pagos (
    id SERIAL PRIMARY KEY,
    cita_id INT NOT NULL REFERENCES citas(id) ON DELETE RESTRICT,
    usuario_id INT NOT NULL REFERENCES usuarios(id) ON DELETE RESTRICT,
    monto_total NUMERIC(10, 2) NOT NULL CHECK (monto_total >= 0),
    metodo_pago VARCHAR(30) NOT NULL CHECK (metodo_pago IN ('Efectivo', 'Tarjeta', 'Transferencia')),
    fecha_hora TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

-- ==========================================
-- 4. ADMINISTRACIÓN, SEGURIDAD Y AUDITORÍA (REQUISITOS DBA)
-- ==========================================
CREATE TABLE IF NOT EXISTS sesiones_activas (
    id UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    usuario_id INT NOT NULL REFERENCES usuarios(id) ON DELETE CASCADE,
    inicio_sesion TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    ultima_actividad TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    activa BOOLEAN NOT NULL DEFAULT TRUE
);

CREATE TABLE IF NOT EXISTS auditoria (
    id BIGSERIAL PRIMARY KEY,
    fecha_hora TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    usuario_id INT REFERENCES usuarios(id) ON DELETE SET NULL,
    rol VARCHAR(20),
    base_datos VARCHAR(20) NOT NULL CHECK (base_datos IN ('PostgreSQL', 'MongoDB', 'Sistema')),
    accion VARCHAR(50) NOT NULL,
    detalle TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS historial_backups (
    id SERIAL PRIMARY KEY,
    usuario_id INT NOT NULL REFERENCES usuarios(id) ON DELETE RESTRICT,
    fecha_hora TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    archivo_nombre VARCHAR(255) NOT NULL,
    incluye_sql BOOLEAN NOT NULL DEFAULT TRUE,
    incluye_nosql BOOLEAN NOT NULL DEFAULT TRUE
);
