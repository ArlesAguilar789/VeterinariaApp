-- Script de referencia para datos semilla iniciales.
-- Nota: La aplicación ejecuta DatabaseInitializer.cs automáticamente al iniciar
-- si la tabla `usuarios` está vacía, generando hashes BCrypt válidos.

INSERT INTO especies (nombre) VALUES ('Perro'), ('Gato'), ('Ave'), ('Conejo')
ON CONFLICT (nombre) DO NOTHING;

INSERT INTO especialidades (nombre) VALUES
('Medicina General'),
('Cirugía Veterinaria'),
('Vacunación y Prevención')
ON CONFLICT (nombre) DO NOTHING;

INSERT INTO servicios (nombre, precio_base) VALUES
('Consulta General', 450.00),
('Vacunación Anual', 380.00),
('Desparasitación', 220.00),
('Limpieza Dental', 1250.00),
('Curación y Sutura Menor', 850.00),
('Biometría Hemática', 520.00);

INSERT INTO medicamentos (nombre, presentacion, stock) VALUES
('Desparasitante Interno', 'Tableta 10mg', 45),
('Amoxicilina Veterinaria', 'Suspensión 250mg/5ml', 24),
('Meloxicam', 'Gotas orales 1.5mg/ml', 30),
('Vacuna Polivalente Canina', 'Ampolleta 1ml', 18),
('Vacuna Triple Felina', 'Ampolleta 1ml', 15),
('Limpiador Ótico Clorhexidina', 'Frasco 120ml', 20);
