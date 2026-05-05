# Diccionario de Datos

El sistema opera mediante una estrategia de "Dual-Database" (Doble Base de Datos) para separar los datos recién extraídos por la IA (zona de cuarentena) de los datos contables oficiales.

---

## 1. Base de Datos de Cuarentena (PostgreSQL)

**Base de datos:** `crolas`

### 1.1 Tabla: `facturas_glosa`
Almacena el encabezado y metadatos del correo de una factura procesada por IA.

| Campo | Tipo | Descripción |
|-------|------|-------------|
| `id` | Serial (PK) | Identificador único interno. |
| `codigo_factura` | Varchar | Número completo de la factura (Ej: FEL12345). |
| `prefijo_factura` | Varchar | Prefijo extraído (Ej: FEL). |
| `valor_total_glosado` | Decimal | Sumatoria automática de las glosas hijas asociadas. |
| `total_valor_factura` | Decimal | Valor total de cobro de la factura. |
| `hoja_inicio` / `hoja_fin` | Int | Rango de páginas donde la IA detectó la tabla. |
| `empresa_objecion` | Varchar | EPS origen (SURA, PREVISORA, etc). |
| `correo_origen` | Varchar | Correo desde el que se recibió el PDF. |
| `id_correo` | Varchar | UID de IMAP para evitar duplicados. |
| `estado_auditoria` | Varchar | Estado vital: `Pendiente`, `Aprobado`, `Rechazado`. |

### 1.2 Tabla: `motivos_glosa`
Contiene los ítems individuales objetados dentro de una factura.

| Campo | Tipo | Descripción |
|-------|------|-------------|
| `id` | Serial (PK) | Identificador de la glosa. |
| `codigo_factura` | Varchar | Referencia a `facturas_glosa`. |
| `tipo_objecion` | Varchar | Categoría (GL, DV, Tarifas, Soporte). |
| `valor_objetado` | Decimal | Valor descontado para este ítem. |
| `motivo` | Text | Texto descriptivo devuelto por OpenAI. |
| `codigo_item_fac` | Varchar | Código médico o de insumo. |
| `codigo_detalle_obje`| Varchar | Código específico de la objeción (Ej. 6.08). |

---

## 2. Base de Datos ERP Producción (SQL Server)

**Base de datos:** `jarb`
Esta base de datos solo recibe inserciones, no modificaciones ni borrados desde la API web. 

### 2.1 Tabla: `T_Objeciones_EF` (Cabecera)
| Campo | Mapeo C# | Descripción |
|-------|----------|-------------|
| `Id_Objecion` | Autoincremental | Primary Key ERP. |
| `Prefijo` | `factura.PrefijoFactura` | Prefijo FEL o FFE. |
| `Numero_Factura`| `codigoLimpio` | Parte numérica de la factura. |
| `Valor_Objecion`| `valorGlosaInsert` | El valor exacto a glosar. |
| `Fecha_Registro`| `DateTime.Now` | Fecha real de inserción al ERP. |
| `Id_Usuario` | Fijo: `1` | Usuario automático (Sistema). |

### 2.2 Tabla: `T_Objeciones_Detalle_EF` (Detalle)
| Campo | Mapeo C# | Descripción |
|-------|----------|-------------|
| `Id_Objecion` | FK | Vincula a `T_Objeciones_EF`. |
| `Motivo_Gral_Objecion` | "G" | G de Glosa. |
| `Tipo_Respuesta` | "A" | Estado de respuesta inicial. |
| `Valor_Objecion_Detalle`| `valorGlosaInsert`| Valor monetario del detalle. |
