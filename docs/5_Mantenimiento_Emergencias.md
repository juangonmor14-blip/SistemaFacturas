# Kit de Mantenimiento y Emergencias

Este documento técnico de contingencia y administración está dirigido al DBA o Administrador de Sistemas de la clínica.

---

## 1. Plan de Backups (Copias de Seguridad)

Para salvaguardar la integridad de la información del sistema, se deben respaldar tres componentes críticos:

1.  **PostgreSQL (Staging & Métricas)**:
    Contiene la caché de facturas leídas, los motivos detallados por la IA y el consumo acumulado de tokens.
    - *Comando diario recomendado (programado en el Administrador de Tareas)*:
      ```powershell
      pg_dump -U postgres -d crolas -F c -f "C:\Backups\crolas_db.dump"
      ```
2.  **Archivos Físicos (Adjuntos PDF)**:
    Los documentos descargados desde Gmail se almacenan localmente antes de ser procesados y auditados.
    - *Ruta local por defecto*: `C:\SistemaFacturas\Adjuntos`
    - Se recomienda configurar una copia diferencial diaria o sincronización hacia almacenamiento seguro en la nube.
3.  **SQL Server (ERP Contable)**:
    La base de datos `jarb` cuenta con sus propios esquemas de copia de seguridad administrados por el DBA del hospital.

---

## 2. Depuración y Logs (Serilog)

El sistema utiliza la librería **Serilog** para registrar todas las operaciones en archivos planos rotativos.
- **Ruta de logs**: Carpeta `/logs` en la raíz de la aplicación.
- Los logs se dividen diariamente de forma automática.
- Ante bloqueos del servicio o fallos inesperados de red con Gmail, inspecciona los registros filtrando por las etiquetas `[ERR]` (Error) o `[FTL]` (Fatal).

---

## 3. Resolución de Problemas Frecuentes (FAQ Técnico)

### A. Fallo de Conectividad con la Carpeta Compartida (`\\192.168.0.242`)
- **Síntoma**: Advertencias al aprobar facturas que indican que el PDF no pudo guardarse en red (`Fallo WNetAddConnection2 (1326)` o similares).
- **Causa**: Las credenciales de red del usuario configurado en el `appsettings.json` (`NetworkSettings:User` y `NetworkSettings:Password`) han expirado o cambiado.
- **Solución**:
  1. Verifica que la cuenta de red del usuario (ejemplo: `daniel.guevara`) tenga su contraseña activa y no esté bloqueada en el Active Directory.
  2. Modifica el archivo `appsettings.json` con los datos válidos.
  3. Ejecuta en la consola de comandos de Windows: `net use \\192.168.0.242\compartida /delete /y` para limpiar cualquier sesión residual activa.
  4. Reinicia el Servicio de Windows `SistemaJARB`.

### B. Error `Insufficient Quota` (Límite de API de OpenAI)
- **Síntoma**: La IA no procesa correos y devuelve un código HTTP 429.
- **Solución**: El robot automáticamente mantendrá los correos como "No Leídos" en Gmail para evitar pérdida de información. Realiza la recarga del saldo en dólares de tu cuenta en la plataforma de OpenAI (`platform.openai.com`). El worker reanudará el análisis en su próximo ciclo de 60 segundos.

---

## 4. Titularidad del Sistema
El presente manual de mantenimiento y todo el ecosistema del **Sistema JARB** es propiedad exclusiva de **Juan Pablo González Moreno (C.C 1.141.114.396)**. Cualquier cambio en la infraestructura del hospital que comprometa las licencias o requiera reinstalaciones debe ser coordinado con el propietario.
