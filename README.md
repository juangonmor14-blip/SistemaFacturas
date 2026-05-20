# Sistema JARB V2.5.1 — Monitor de Glosas con IA

**Autor y Propietario de Derechos:** Juan Pablo González Moreno (C.C 1.141.114.396)  
**Licenciatario Autorizado:** GRUPO EMPRESARIAL JARBSALUD IPS S.A.S. (Licencia Comercial No Exclusiva)  

---

El **Sistema JARB** es una aplicación monolítica empresarial desarrollada en **.NET 8** (C#) y optimizada para la automatización, clasificación, auditoría y persistencia de glosas médicas provenientes de correos masivos de aseguradoras (EPS). 

Esta plataforma integra flujos automatizados de Inteligencia Artificial (LLM) con el ERP contable de la clínica para agilizar la toma de decisiones contables por parte de auditores humanos.

---

## 🚀 Características Principales

1.  **Worker de Correo (IMAP)**: Monitorea buzones de entrada, descarga archivos PDF adjuntos y aplica políticas anti-fallo (revirtiendo el estado a "No Leído" en Gmail ante errores para evitar pérdida de datos).
2.  **Extracción de Información con IA**:
    -   **Flujo Digital**: Extracción de texto nativo con `PdfPig` para optimizar latencia y costes.
    -   **Flujo Escáner**: Rasterización de páginas a imagen con `SkiaSharp` y procesamiento visual con modelos de visión de OpenAI.
3.  **Auditoría y Panel Web Interactivos**:
    -   Dashboard interactivo con gráficas dinámicas de volumen y distribución por EPS.
    -   Tarjetas métricas clicables con accesos directos rápidos hacia las pestañas de detalle.
    -   Buscador reactivo con filtro automático al escribir (debounce de 500ms).
    -   Reinicio automático de scroll al cambiar de sección.
4.  **Capa de Integración Dual**:
    -   Almacenamiento de cuarentena y control de gasto persistente de OpenAI en **PostgreSQL**.
    -   Inyección transaccional aprobada directamente en el ERP corporativo en **SQL Server**.
    -   Copia automática de archivos PDF de soporte al servidor compartido de red (`\\192.168.0.242`).

---

## 📚 Documentación del Proyecto

La documentación detallada se encuentra organizada en la carpeta `/docs` del repositorio:

1.  [1. Arquitectura Técnica](docs/1_Arquitectura_Tecnica.md)
2.  [2. Diccionario de Datos](docs/2_Diccionario_Datos.md)
3.  [3. Guía de Despliegue en Producción](docs/3_Guia_Despliegue_Produccion.md)
4.  [4. Manual de Usuario (Auditores)](docs/4_Manual_Usuario.md)
5.  [5. Mantenimiento y Emergencias](docs/5_Mantenimiento_Emergencias.md)
6.  [6. Licencia y Términos Comerciales](docs/6_Terminos_Licencia_Comercial.md)

---

## 🛠️ Tecnologías y Entorno
-   **Backend**: C# / .NET 8.0 (ASP.NET Core, EF Core, MailKit, Microsoft.Data.SqlClient).
-   **Frontend**: HTML5, CSS Vanilla (Glassmorphism), Vanilla JavaScript, Chart.js, Lucide Icons.
-   **IA & PDFs**: OpenAI API (GPT-4 Turbo / Vision), PdfPig, SkiaSharp.
-   **Bases de Datos**: PostgreSQL 16 (Staging) y SQL Server (ERP).

---

**© 2026, Juan Pablo González Moreno.** Todos los derechos reservados.
