# Diccionario de Datos

El sistema opera mediante una arquitectura de **Base de Datos Dual (Staging vs. ERP)** para aislar la zona de pre-auditoría por Inteligencia Artificial de las inserciones contables reales del hospital.

---

## 1. Base de Datos de Cuarentena (PostgreSQL)

**Base de datos:** `crolas`

### 1.1 Tabla: `facturas_glosa`
Contiene el encabezado y metadatos de las facturas extraídas por el motor de IA.

| Campo | Tipo | Descripción |
| :--- | :--- | :--- |
| `id` | Serial (PK) | Identificador autoincremental de control. |
| `codigo_factura` | Varchar | Código completo de la factura (Prefijo + Número). |
| `prefijo_factura` | Varchar | Prefijo de facturación electrónica (ej: FEL, FFE). |
| `valor_total_glosado` | Decimal | Sumatoria total de las glosas hijas asociadas a esta factura. |
| `total_valor_factura` | Decimal | Valor total facturado reportado en el soporte. |
| `hoja_inicio` / `hoja_fin` | Int | Rango de páginas del PDF donde la IA localizó la tabla de objeciones. |
| `empresa_objecion` | Varchar | Razón social de la aseguradora (EPS) extraída del PDF. |
| `correo_origen` | Varchar | Buzón origen de la aseguradora del cual se extrajo el correo. |
| `id_correo` | Varchar | Identificador único de IMAP para impedir duplicados de lectura. |
| `estado_auditoria` | Varchar | Estado de la revisión: `Pendiente`, `Aprobado` (limpia) o `Rechazado` (glosada/devuelta). |

### 1.2 Tabla: `motivos_glosa`
Detalle de las objeciones por ítems para cada factura cargada.

| Campo | Tipo | Descripción |
| :--- | :--- | :--- |
| `id` | Serial (PK) | Identificador único del detalle. |
| `codigo_factura` | Varchar | Código de factura de referencia (Llave foránea virtual). |
| `tipo_objecion` | Varchar | Categoría de la objeción: `GL` (Glosa parcial), `DV` (Devolución total). |
| `valor_objetado` | Decimal | Monto monetario objetado para esta fila. |
| `motivo` | Text | Descripción textual del motivo de objeción suministrado por la IA. |
| `codigo_item_fac` | Varchar | Código de insumo o servicio médico objetado. |
| `codigo_detalle_obje`| Varchar | Código oficial de objeción (según resoluciones vigentes, ej: `6.08`). |

### 1.3 Tabla: `sistema_metricas`
Almacena configuraciones e históricos acumulados persistentes de la API de OpenAI.

| Campo | Tipo | Descripción |
| :--- | :--- | :--- |
| `clave` | Varchar (PK) | Nombre único de la métrica (ej: `TotalInputTokens`, `TotalOutputTokens`). |
| `valor` | Bigint | Valor numérico almacenado de la métrica. |
| `ultima_actualizacion` | Timestamp | Fecha y hora UTC del último incremento. |

---

## 2. Base de Datos ERP Producción (SQL Server)

**Base de datos:** `jarb`  
El sistema únicamente tiene permisos de lectura e inserción para registrar los datos una vez la auditoría es validada. No altera los registros previamente guardados en el ERP.

### 2.1 Tabla: `T_Objeciones_EF` (Cabecera de Objeciones)
| Campo | Tipo SQL | Mapeo C# | Descripción |
| :--- | :--- | :--- | :--- |
| `Id_Objecion` | Int (PK) | Autoincremental | Clave primaria generada por el ERP SQL Server. |
| `Prefijo` | Varchar | `factura.PrefijoFactura` | Prefijo de facturación electrónica. |
| `Numero_Factura`| Varchar | `codigoLimpio` | Parte estrictamente numérica de la factura. |
| `Valor_Objecion`| Decimal | `valorGlosaInsert` | Monto total ingresado al ERP como objeción. |
| `Fecha_Registro`| DateTime | `DateTime.Now` | Fecha y hora local de inyección contable. |
| `Id_Usuario` | Int | Fijo: `1` | Usuario automático (Auditoría IA). |

### 2.2 Tabla: `T_Objeciones_Detalle_EF` (Detalle de Objeciones)
| Campo | Tipo SQL | Mapeo C# | Descripción |
| :--- | :--- | :--- | :--- |
| `Id_Objecion` | Int (FK) | `Id_Objecion` | Enlace a la cabecera correspondiente. |
| `Motivo_Gral_Objecion`| Char(1) | Fijo: `"G"` | Indica "G" para auditorías originadas por Glosa. |
| `Tipo_Respuesta` | Char(1) | Fijo: `"A"` | Indicador inicial de auditoría. |
| `Valor_Objecion_Detalle`| Decimal| `valorGlosaInsert` | Valor asignado a esta línea de detalle en el ERP. |

---

## 3. Titularidad y Licenciamiento del Software
Los esquemas de bases de datos de cuarentena (`PostgreSQL`), APIs de integración, código de inyección y lógica de negocio descritos en este diccionario de datos forman parte del software propietario y exclusivo de **Juan Pablo González Moreno (C.C 1.141.114.396)** y se utilizan en **JARBSALUD IPS S.A.S.** bajo licencia de uso comercial no exclusiva.
