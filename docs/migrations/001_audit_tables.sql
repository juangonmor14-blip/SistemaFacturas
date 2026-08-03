-- ============================================================
-- Script de creación de tablas de Auditoría y Analytics
-- SistemaJARB — Ejecutar en la base de datos: crolas (PostgreSQL)
-- ============================================================

-- 1. Costo por operación de IA (por cada PDF procesado)
CREATE TABLE IF NOT EXISTS audit_costos_operacion (
    id                  SERIAL PRIMARY KEY,
    id_correo           VARCHAR(255),
    codigo_factura      VARCHAR(50),
    fecha_operacion     TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    tokens_entrada      INTEGER NOT NULL DEFAULT 0,
    tokens_salida       INTEGER NOT NULL DEFAULT 0,
    tokens_total        INTEGER NOT NULL DEFAULT 0,
    costo_usd           DECIMAL(10,6) NOT NULL DEFAULT 0,
    modelo_ia           VARCHAR(50) NOT NULL DEFAULT 'gpt-4o',
    tiempo_ejecucion_ms INTEGER NOT NULL DEFAULT 0,
    tamano_pdf_kb       INTEGER NOT NULL DEFAULT 0,
    paginas_pdf         INTEGER NOT NULL DEFAULT 0,
    flujo               VARCHAR(20) NOT NULL DEFAULT 'Texto',
    resultado           VARCHAR(20) NOT NULL DEFAULT 'Exitoso',
    error_detalle       TEXT
);

CREATE INDEX IF NOT EXISTS idx_audit_costos_fecha ON audit_costos_operacion (fecha_operacion DESC);
CREATE INDEX IF NOT EXISTS idx_audit_costos_resultado ON audit_costos_operacion (resultado);

-- 2. Rendimiento por ciclo del worker IMAP
CREATE TABLE IF NOT EXISTS audit_rendimiento_worker (
    id                  SERIAL PRIMARY KEY,
    fecha_inicio        TIMESTAMPTZ NOT NULL,
    fecha_fin           TIMESTAMPTZ,
    duracion_total_ms   INTEGER NOT NULL DEFAULT 0,
    correos_encontrados INTEGER NOT NULL DEFAULT 0,
    correos_procesados  INTEGER NOT NULL DEFAULT 0,
    correos_fallidos    INTEGER NOT NULL DEFAULT 0,
    correos_omitidos    INTEGER NOT NULL DEFAULT 0,
    tokens_ciclo        INTEGER NOT NULL DEFAULT 0,
    costo_ciclo_usd     DECIMAL(10,6) NOT NULL DEFAULT 0,
    memoria_mb_inicio   DECIMAL(8,2) NOT NULL DEFAULT 0,
    memoria_mb_fin      DECIMAL(8,2) NOT NULL DEFAULT 0
);

CREATE INDEX IF NOT EXISTS idx_audit_worker_fecha ON audit_rendimiento_worker (fecha_inicio DESC);
