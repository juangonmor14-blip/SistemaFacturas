# Kit de Mantenimiento y Emergencias

Este documento va dirigido al Administrador del Sistema / DBA. Proporciona instrucciones sobre cómo reaccionar ante desastres, mantener el sistema a flote y manejar la retención de datos.

## 1. Copias de Seguridad (Backups)

El sistema usa dos bases de datos y almacena archivos físicos. Debes aplicar políticas de backup sobre tres puntos:

1. **PostgreSQL (Staging):** Aquí está todo el registro puro de IA.
   - *Comando sugerido (Cronjob diario):* 
     `pg_dump -U dofranne -W -F t crolas > "C:\Backups\crolas_%date:~-4,4%%date:~-10,2%%date:~-7,2%.tar"`
2. **SQL Server (ERP):** El ERP de la clínica (`jarb`) asume políticas de backup propias de gerencia, pero se sugiere confirmarlas.
3. **Archivos Físicos (PDFs):** Todos los soportes de las facturas se descargan en la ruta definida en `appsettings.json` -> `AttachmentsPath`.
   - *Ruta Actual:* `C:\SistemaFacturas\Adjuntos`
   - Configura una sincronización en la nube (OneDrive/Google Drive) o un Backup diferencial diario de esta carpeta, ya que si se borra, los auditores no podrán ver el botón "Soportes".

## 2. Monitoreo de Errores (Logs)

El sistema no "muere en silencio". Utiliza **Serilog** para generar bitácoras de texto sin depender de la consola.

- **Ruta de Logs:** `/Logs/sistema-{fecha}.txt` dentro de la carpeta raíz de la aplicación.
- Estos archivos giran diariamente (`rollingInterval: Day`).
- En caso de un fallo inesperado o un correo que trabe el sistema, busca la etiqueta `[FTL]` (Fatal) o `[ERR]` (Error) en el log del día correspondiente.

## 3. Comportamiento en Emergencias (Troubleshooting)

### A. La IA arroja error 429 (`insufficient_quota`)
- **Problema:** La tarjeta de crédito asociada a OpenAI no tiene fondos, o superaste el límite mensual de uso.
- **Acción:** El sistema automáticamente pondrá los correos que intentaba procesar en estado "No Leído" (Unread) en Gmail para que no se pierdan. Para arreglarlo, entra a `platform.openai.com`, recarga el saldo, y el sistema solo retomará la lectura.

### B. El Dashboard muestra error de "TLS 1.0 no soportado" conectando a SQL
- **Problema:** El SQL Server corporativo (antiguo) usa un cifrado viejo, y .NET 8 lo rechaza por seguridad.
- **Acción:** En el `appsettings.json`, asegúrate de que el Connection String del SQL Server incluya `TrustServerCertificate=true;` al final. A largo plazo, el DBA de la clínica debe habilitar TLS 1.2 en su servidor Microsoft SQL Server.

## 4. Scripts de Limpieza (Opcional - Purga Anual)

La tabla de PostgreSQL `facturas_glosa` y la carpeta de `Adjuntos` crecerán con los meses. Una vez al año, es recomendable purgar los datos aprobados para liberar disco.

*Script PostgreSQL:*
```sql
-- Eliminar metadatos temporales de más de 12 meses donde la auditoría ya finalizó.
DELETE FROM motivos_glosa WHERE codigo_factura IN (SELECT codigo_factura FROM facturas_glosa WHERE estado_auditoria = 'Aprobado' AND fecha_creacion < NOW() - INTERVAL '1 year');
DELETE FROM facturas_glosa WHERE estado_auditoria = 'Aprobado' AND fecha_creacion < NOW() - INTERVAL '1 year';
```
