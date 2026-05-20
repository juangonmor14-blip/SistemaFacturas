# CHANGELOG — Sistema JARB

Todos los cambios importantes del sistema están documentados en este archivo.  
Formato basado en [Keep a Changelog](https://keepachangelog.com/es/1.0.0/).

---

## [2.5.1] — 2026-05-20 (Versión Actual)

### Añadido
- **Métricas Clicables en Panel**: Las tarjetas de indicadores principales del Dashboard ahora actúan como enlaces rápidos. Al hacer clic en ellas, redirigen de forma inmediata a la pestaña pertinente (`Facturas`, `Remitentes` o `Rendimiento e IA`).
- **Reseteo de Scroll en Navegación**: Se integró un comando de reinicio de la posición de la ventana (`window.scrollTo`) en la función de cambio de pestañas. Al cambiar de módulo, el scroll se sitúa en la parte superior automáticamente.
- **Nueva Declaración de Licencia y Propiedad Intelectual**: Creación del contrato formal de licencia (`LICENCIA.md` y `docs/6_Terminos_Licencia_Comercial.md`) estableciendo los derechos de autor de **Juan Pablo González Moreno (C.C 1.141.114.396)**, y limitando el derecho de uso de **JARBSALUD IPS S.A.S.** a una licencia comercial no exclusiva sin derechos de reventa.

### Corregido
- **Fallo Crítico de Navegación (Pestaña Rendimiento)**: Se solucionó un bug en la función de JavaScript `showTab()` donde la ausencia de la clave `health` en el mapa de títulos arrojaba una excepción `TypeError` no controlada, congelando toda la navegación lateral del panel.

---

## [2.5.0] — 2026-05-08

### Añadido
- **Sincronización en Red (Shared Drive)**: Se implementó la lógica para montar automáticamente la ruta `\\192.168.0.242\compartida\SOPORTES\glosas` vía `net use` y hacer copia de seguridad automática de los PDFs de soporte al crear una objeción en el ERP.
- **Interactividad Frontend (Premium UI)**: Integración de `Chart.js` para visualización gráfica de volumen de procesamiento y distribución por EPS. Reemplazo de los `alert()` nativos por un sistema de **Toast Notifications** asíncrono y elegante.
- **Búsqueda Reactiva (Debounce)**: La tabla de facturas ahora se filtra automáticamente mientras el usuario escribe, sin necesidad de presionar Enter (500ms de retraso).
- **Corrección Manual de Páginas**: Nuevo botón de guardado rápido ("Guardar Rango") en el Dashboard para corregir permanentemente los números de página de inicio/fin de un PDF en la base de datos si la IA los detectó incorrectamente.
- **Acciones Rápidas (Portapapeles)**: Iconos de copia de 1 clic para los números de factura.
- **Monitoreo de Tokens Persistente**: Migración del tracking de OpenAI a PostgreSQL. El consumo de tokens de entrada/salida y el costo financiero en USD ahora sobreviven a los reinicios del servidor y se muestran en tiempo real en la barra de salud.
- **Analizador Histórico IMAP (`SqlTest`)**: Se adaptó la herramienta de consola para ejecutar escaneos masivos en Gmail (con MailKit) en rangos de fechas (ej. Enero-Abril) y generar reportes financieros/volumen sin colapsar el servicio principal.

---

## [2.4.0] — 2026-04-29

### Añadido
- **Modo DryRun (`Testing:DryRun`)**: Permite simular inserciones de glosas/devoluciones en SQL Server sin afectar la base de datos de producción.
- **Blindaje Anti-Fallo de Correos (`EmailSettings:KeepUnread`)**: Si el procesamiento de un correo falla (ej. saldo insuficiente en OpenAI), el sistema revierte automáticamente el estado del correo a "No Leído" en Gmail usando `RemoveFlagsAsync`, evitando la pérdida de información.
- **Botonera de Auditoría Completa**: El modal de detalle de factura ahora expone 4 acciones: `Validar Factura (Limpia)`, `Crear Glosa (GL)`, `Devolver (Total) (DV)` y `Marcar Pendiente`.
- **Función `procesarObjecion()` en Frontend**: Permite al auditor ingresar el valor de la objeción mediante un `prompt()`, valida el monto contra SQL Server en tiempo real antes de persistir.
- **Alertas diferenciadas DryRun vs. Producción**: El frontend distingue visualmente entre una simulación (🧪) y una inserción real (✅) en producción.
- **CRUD de Remitentes Autorizados**: Endpoint completo para agregar, habilitar/deshabilitar y eliminar correos de la lista blanca desde el panel web.
- **Script de Diagnóstico Dual (`SqlTest`)**: Herramienta de línea de comandos para consultar el estado de ambas bases de datos (PostgreSQL y SQL Server) de forma simultánea.

### Corregido
- **Bug crítico `apiFetch()`**: La función principal de comunicación con la API en el frontend tenía una firma incorrecta que impedía el envío de cuerpos `POST/PUT`. Corregido a `apiFetch(path, method, body)`.
- **Encoding de caracteres en `index.html`**: Restaurado el archivo HTML desde la versión compilada de referencia para eliminar caracteres Unicode corruptos introducidos por PowerShell.
- **Columnas incorrectas en `SqlTest`**: El script de diagnóstico usaba nombres de columnas asumidos (`IdObjecion`, `CodigoFactura`) en lugar de los nombres reales del ERP (`Id`, `Documento`).

### Seguridad
- Advertencia de TLS 1.0 identificada en la conexión a SQL Server. Se recomienda actualizar el servidor a TLS 1.2.

---

## [2.3.0] — 2026-04-27

### Añadido
- Conectividad validada con SQL Server ERP (`SERVIDORJARB\JARBSQLSERVER`) usando `Microsoft.Data.SqlClient`.
- Lógica de reglas de negocio financieras en `DashboardController`: validación cruzada de montos de Glosa y Devolución contra la tabla `T_Factura_EF` de SQL Server antes de insertar.
- Inserción transaccional en `T_Objeciones_EF` y `T_Objeciones_Detalle_EF`.
- Inyección de `IConfiguration` en `DashboardController` para lectura de parámetros de prueba.

---

## [2.2.0] — 2026-04-25

### Añadido
- Monitor de salud del sistema (`SystemHealthMonitor`): registra tiempo de actividad, RAM consumida y promedio de segundos de procesamiento de IA.
- Endpoint `GET /api/dashboard/health` con alertas de errores recientes.
- Panel de alertas en el frontend para visualizar errores de extracción PDF.

---

## [2.1.0] — 2026-04-24

### Añadido
- Dashboard completo con métricas en tiempo real.
- Tabla paginada de facturas con búsqueda reactiva.
- Modal de detalle de glosa con lista de motivos.
- Modal de escaneo histórico con rango de fechas para reprocesar correos antiguos.
- Integración con visor de PDFs incrustado vía URL relativa (`/archivos_pdf/...`).

---

## [2.0.0] — 2026-04-21

### Añadido
- **Migración completa de Python a C#/.NET 8.** Fin del soporte del sistema `AppCategorizador` (Python/PySide6).
- Worker IMAP (`GmailTriggerService`) con ciclo de 60 segundos para lectura de correos No Leídos.
- Motor de extracción PDF con flujo dual: texto directo (PdfPig) y fallback de imágenes (OCR con OpenAI Vision).
- Integración con OpenAI GPT-4 Turbo para clasificación automática de datos de facturación.
- Persistencia en PostgreSQL (`crolas`) usando Entity Framework Core.
- API REST con autenticación por Cookie de sesión.
- Compilación como ejecutable autónomo.

---

**© 2026, Juan Pablo González Moreno.** Todos los derechos reservados.
