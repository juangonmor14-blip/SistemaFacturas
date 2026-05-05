# Guía de Despliegue en Producción

Esta guía contiene los pasos técnicos exactos para instalar la aplicación en el servidor corporativo de JARB Salud como un proceso en background (Servicio de Windows), para que arranque de forma automática con el equipo.

## 1. Requisitos Previos (Servidor Producción)

1. **.NET 8 Hosting Bundle:** Necesario si se usa IIS. Alternativamente, el SDK completo de .NET 8.
2. **PostgreSQL 16:** Instalado en `localhost` con superusuario operativo (o conexión externa configurada).
3. **Acceso a Carpeta:** El sistema debe tener permisos de escritura en la carpeta donde guarde los archivos (Ej: `C:\SistemaFacturas\Adjuntos`).

## 2. Compilación Final (Publish)

Desde el entorno de desarrollo o consola, ejecuta este comando para crear el ejecutable autocontenido y ultrarrápido optimizado para la arquitectura Windows x64:

```powershell
dotnet publish ApiFacturas\ApiFacturas.csproj -c Release -r win-x64 --self-contained true -o C:\Deploy\SistemaJARB
```

## 3. Instalación como Servicio de Windows (Background)

Para garantizar que el sistema nunca muera si se cierra una ventana, se instalará como un "Windows Service". 

1. Abre **PowerShell como Administrador**.
2. Ejecuta la herramienta de creación de servicios de Windows:
```powershell
New-Service -Name "SistemaJARB_AI" -BinaryPathName "C:\Deploy\SistemaJARB\ApiFacturas.exe" -DisplayName "JARB IA Glosas" -StartupType Automatic
```
3. Inicia el servicio:
```powershell
Start-Service -Name "SistemaJARB_AI"
```

*Nota: Para ver los logs de errores si el servicio no levanta, revisa el Visor de Eventos de Windows (Event Viewer).*

## 4. Archivo `appsettings.json` de Producción

En la carpeta final `C:\Deploy\SistemaJARB`, asegúrate de que el archivo `appsettings.json` tenga la configuración crítica de producción activa:

```json
{
  "EmailSettings": {
    "KeepUnread": false,
    "MaxEmailsPerCiclo": 0   // <-- 0 significa procesar TODOS los correos sin límite.
  },
  "Testing": {
    "DryRun": false          // <-- false indica que SÍ escribirá en SQL Server oficial.
  },
  "OpenAISettings": {
    "Model": "gpt-4-turbo",
    "SaldoInicialUSD": 5.00  // Actualizar según la última recarga de tarjeta en la cuenta de OpenAI.
  }
}
```

## 5. Accesibilidad Red / Firewall

Para que los auditores puedan ingresar desde sus computadores (y no solo desde el servidor), debes permitir el puerto de ejecución (ej. 5117) a través del Firewall de Windows Defender.

```powershell
New-NetFirewallRule -DisplayName "JARB Web Port" -Direction Inbound -LocalPort 5117 -Protocol TCP -Action Allow
```
Los auditores entrarán a: `http://[IP-DEL-SERVIDOR]:5117`
