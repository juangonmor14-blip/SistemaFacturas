# Manual de Arquitectura Técnica

## 1. Visión General del Sistema
El **SistemaJARB V2.5.1** es una solución monolítica de nivel empresarial diseñada para garantizar transaccionalidad, velocidad y control humano sobre la extracción de datos realizada por Modelos de Inteligencia Artificial (LLM).

## 2. Componentes Principales

### 2.1. IMAP Worker Service (`GmailTriggerService.cs`)
- **Propósito:** Conexión persistente mediante protocolo IMAP a la cuenta de correo de la clínica (`carterajarbsalud@gmail.com`).
- **Flujo:** Monitorea y extrae correos "No Leídos" enviados por las aseguradoras (EPS) registradas en la lista blanca, descarga soportes PDF y los envía al procesador.
- **Resiliencia:** Si el procesamiento IA falla o se agotan los créditos, revierte el flag del correo a "No Leído" para asegurar que ningún documento se pierda.

### 2.2. Motor de IA (`PdfProcessorService.cs`)
- **Flujo Primario (Texto Nacio):** Utiliza la librería `PdfPig` para extraer el texto directamente si el PDF es digital. Esto ahorra costes y reduce la latencia.
- **Flujo Fallback (Visión/OCR):** Si la factura está escaneada o es una imagen, `SkiaSharp` rasteriza las páginas a formato de imagen para procesarlas con los modelos GPT-4 Vision de OpenAI.
- **Prompting:** Aplica un prompt sistémico estricto que obliga a la IA a retornar un JSON tipado bajo la estructura del negocio (`FacturaJsonResult`).

### 2.3. Capa de Datos Transaccional (`PostgresFacturaService.cs` y `DashboardController.cs`)
- **PostgreSQL (Staging & Métricas):** Zona de cuarentena donde se almacena la lectura inicial e histórica de la IA (tablas `facturas_glosa` y `motivos_glosa`), y se rastrea el consumo acumulado y costo en USD de los tokens OpenAI.
- **SQL Server (ERP Producción):** Al validar o crear una objeción en la interfaz web, el sistema inserta registros contables directos en las tablas del ERP (`T_Objeciones_EF` y `T_Objeciones_Detalle_EF`).
- **Sincronización de Red:** Al insertar una objeción, monta de forma automática la ruta compartida (`\\192.168.0.242\compartida`) mediante credenciales de red y copia los soportes PDF organizados por código para garantizar el soporte documental.

### 2.4. Frontend / SPA Interactivo (`index.html`)
- Desarrollado como Single Page Application (SPA) con diseño Glassmorphism responsivo y animaciones fluidas.
- **Controlador de Navegación (`showTab`):** Organiza el panel en cuatro módulos funcionales (`dashboard`, `facturas`, `correos`, `health`). Incluye reinicio de scroll (`window.scrollTo`) para una navegación veloz.
- **Tarjetas Métricas Clicables:** Todas las métricas del panel principal actúan como accesos rápidos e interactivos que redirigen a su respectiva pestaña de detalle (ej. "Correos Procesados" redirige a Remitentes).

---

## 3. Diagrama de Flujo del Sistema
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

---

## 4. Documentación de Endpoints Clave

*   **`GET /api/dashboard/stats`**: Retorna el resumen del procesamiento (correos leídos, montos totales, tokens gastados).
*   **`GET /api/dashboard/health`**: Estado de rendimiento en tiempo real (RAM del servidor, uptime, alertas de error y desglose financiero de OpenAI).
*   **`POST /api/dashboard/facturas/{codigo}/estado`**: Registra la decisión del auditor (Validar limpia, Crear Glosa o Devolución). Realiza la inyección contable y copia de archivos a la red compartida.
*   **`POST /api/worker/start` / `stop`**: Arranca o detiene el hilo del worker que monitorea el correo electrónico.
