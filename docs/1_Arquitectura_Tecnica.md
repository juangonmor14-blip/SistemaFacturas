# Manual de Arquitectura Técnica

## 1. Visión General del Sistema
El **SistemaJARB V2.5** es una solución monolítica que sustituye la arquitectura de scripts aislados. Está diseñado para garantizar transaccionalidad, velocidad y control humano sobre la extracción de datos de IA.

## 2. Componentes Principales

### 2.1. IMAP Worker Service (`GmailTriggerService.cs`)
- **Propósito:** Conexión constante a un buzón de Gmail (`carterajarbsalud@gmail.com`).
- **Flujo:** Extrae correos marcados como "No Leídos", descarga archivos PDF anexos y los envía al procesador.
- **Resiliencia:** Implementa un patrón Try/Catch. Si la IA falla, revierte el flag del correo a "No Leído" para que no se pierda.
- **Escalabilidad:** Procesamiento controlado por lotes mediante el parámetro `MaxEmailsPerCiclo`.

### 2.2. Motor de IA (`PdfProcessorService.cs`)
- **Flujo Primario (Texto):** Utiliza `PdfPig` para extraer texto nativo. Es ultrarrápido y consume pocos tokens de IA.
- **Flujo Fallback (Visión):** Si el PDF es un documento escaneado, utiliza `SkiaSharp` para renderizar imágenes JPEG y emplea el modelo GPT-4 Vision.
- **Prompting:** Utiliza un *System Prompt* estructurado que obliga a OpenAI a devolver un JSON con una estructura estricta (`FacturaJsonResult` y `GlosaJsonResult`).

### 2.3. Capa de Datos Transaccional (`PostgresFacturaService.cs` y `DashboardController.cs`)
- **PostgreSQL (Staging):** Guarda la lectura pura de la IA en las tablas `facturas_glosa` y `motivos_glosa`. Funciona como área de cuarentena y almacén **persistente de consumo de tokens OpenAI**.
- **SQL Server (ERP Producción):** Cuando el humano audita la factura desde la interfaz web, el sistema inyecta la cabecera en `T_Objeciones_EF` y los detalles en `T_Objeciones_Detalle_EF`.
- **Sincronización de Red:** Tras la auditoría, el sistema monta automáticamente una ruta compartida (`\\192.168.0.242`) y guarda el PDF de soporte en una carpeta organizada por ID de Objeción, garantizando la trazabilidad documental para todo el hospital.

### 2.4. Frontend / UI (`index.html` y APIs REST)
- Desarrollado como SPA (Single Page Application) servida desde `wwwroot`.
- **APIs:** 
  - `GET /api/dashboard/stats`: Estadísticas en tiempo real.
  - `GET /api/glosas`: Listado de facturas.
  - `POST /api/dashboard/facturas/{codigo}/estado`: Valida una factura o dispara la inserción en SQL Server.

## 3. Diagrama de Flujo (Conceptos)
```
[Gmail (IMAP)] ---> [Worker Service (C#)] ---> [PdfPig / SkiaSharp]
                                                     |
                                                     V
[PostgreSQL (Staging & Tokens)] <--- [JSON Validado] <--- [OpenAI GPT-4 Turbo]
        |
        | (Auditoría Humana Web UI)
        V
[SQL Server ERP (Producción)] ---> Contabilidad de la Clínica
        |
        +---> [Red Compartida \\192.168.0.242] ---> Backup Documental Soportes
```

## 4. Documentación de API (Endpoints Clave)

Todas las APIs están bajo el prefijo `/api` y son documentadas automáticamente por Swagger si se ejecuta en modo Desarrollo (`/swagger`).

* **`GET /api/dashboard/health`**
  Retorna métricas de RAM, Uptime, tiempo IA y **consumo persistente de Tokens OpenAI** en tiempo real.
* **`POST /api/dashboard/facturas/{codigo}/estado`**
  *Body:* `{ "estado": "Aprobado" }`
  Dispara la validación transaccional e inserción hacia el ERP.
* **`POST /api/worker/start` / `stop`**
  Controla el hilo de ejecución del Worker Service para pausar o reactivar la lectura de correos.
