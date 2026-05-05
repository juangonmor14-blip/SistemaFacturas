# SistemaJARB V2.4 - Monitor IA de Glosas

El **SistemaJARB V2.4** es una aplicación monolítica de nivel empresarial (Enterprise-grade) desarrollada en **.NET 8** (C#) para automatizar la extracción, validación y almacenamiento de glosas médicas provenientes de aseguradoras (EPS).

Esta solución reemplaza arquitecturas anteriores fragmentadas (n8n + Python) consolidando todo el flujo en un único motor de alto rendimiento.

## 🚀 Características Principales

1. **Worker Service Autónomo:** Vigila buzones de correo (IMAP), procesa archivos PDF nativamente y aplica un modelo de fallback para documentos escaneados usando IA Vision.
2. **Motor de Inteligencia Artificial:** Integración directa con la API de OpenAI (GPT-4 Turbo) para extracción estructurada de datos médicos, valores facturados y motivos de glosa.
3. **Flujo de Trabajo Dual (Auditoría):**
   - Extrae la información a un entorno seguro (**PostgreSQL**).
   - Proporciona un Dashboard web en tiempo real para la revisión humana.
   - Tras la aprobación del auditor, inyecta la información directamente en el ERP corporativo (**SQL Server**).
4. **Resiliencia y Monitoreo:**
   - Contadores en tiempo real de uso de Tokens IA (Input/Output y Costo USD).
   - Reversión automática de correos (IMAP) si falla el procesamiento IA.
   - Panel de salud integrado con monitoreo de RAM, Uptime y tiempos de respuesta IA.

## 🛠️ Tecnologías Utilizadas

*   **Backend:** C# / .NET 8, ASP.NET Core, Entity Framework Core.
*   **Frontend:** HTML5, CSS Vanilla (Glassmorphism), Vanilla JavaScript, Lucide Icons.
*   **IA & Procesamiento PDF:** OpenAI API, PdfPig (texto), SkiaSharp (Rasterización Vision API).
*   **Bases de Datos:** PostgreSQL 16 (Staging) y SQL Server (ERP Producción).

## 📚 Documentación Completa

La documentación detallada se encuentra en la carpeta `/docs` de este repositorio:

1. [Arquitectura Técnica](docs/1_Arquitectura_Tecnica.md)
2. [Diccionario de Datos](docs/2_Diccionario_Datos.md)
3. [Guía de Despliegue en Producción](docs/3_Guia_Despliegue_Produccion.md)
4. [Manual de Usuario (Auditores)](docs/4_Manual_Usuario.md)
5. [Mantenimiento y Kit de Emergencias](docs/5_Mantenimiento_Emergencias.md)

## 💻 Requisitos del Entorno
*   SDK de .NET 8 instalado.
*   PostgreSQL corriendo en `localhost` con la base de datos `crolas`.
*   Conexión al servidor SQL Server corporativo `SERVIDORJARB\JARBSQLSERVER`.
*   Llave API de OpenAI activa con créditos.

## ▶️ Ejecución Local

1. Configurar los strings de conexión y API keys en `ApiFacturas/appsettings.json`.
2. Abrir terminal en la raíz y ejecutar:
   ```bash
   dotnet run --project ApiFacturas\ApiFacturas.csproj
   ```
3. Acceder al dashboard interactivo en `http://localhost:5117`.
