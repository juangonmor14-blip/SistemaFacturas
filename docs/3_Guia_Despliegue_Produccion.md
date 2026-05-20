# Manual de Despliegue en Producción (Servidor .90)

**Desarrollador y Propietario del Producto:** Juan Pablo González Moreno  
**Licenciatario Autorizado:** GRUPO EMPRESARIAL JARBSALUD IPS S.A.S.  

---

## 1. Visión General del Despliegue
Este manual describe el flujo de instalación y despliegue del **Sistema JARB (Monitor de Glosas)** en el servidor de producción corporativo **`192.168.0.90`**. La aplicación se ejecuta como un **Servicio de Windows** para garantizar disponibilidad continua (24/7), procesamiento automático y resiliencia del worker IMAP sin depender de sesiones de usuario activas.

---

## 2. Pre-requisitos en el Servidor `.90`
Abre una terminal de PowerShell como administrador en el servidor de producción `.90` y verifica:

1.  **Instalación de .NET 8.0**:
    ```powershell
    dotnet --list-runtimes
    ```
    *Si no está instalado, descarga el ASP.NET Core Hosting Bundle 8.0.*
2.  **Base de datos PostgreSQL**:
    ```powershell
    psql --version
    ```
3.  **Conexión con SQL Server principal (ERP)**:
    ```powershell
    Test-NetConnection -ComputerName SERVIDORJARB -Port 1433
    ```
4.  **Acceso a la ruta de red compartida**:
    ```powershell
    Test-Path "\\192.168.0.242\compartida"
    ```

---

## 3. Despliegue de Bases de Datos

### 3.1 Base de Datos de Cuarentena (PostgreSQL)
Desde tu máquina de desarrollo, exporta el esquema actual e impórtalo en el servidor `.90`:
```powershell
# Exportación local
pg_dump -U postgres -d crolas -F c -f C:\backup_jarb.dump

# Importación en servidor .90
psql -U postgres -c "CREATE DATABASE crolas;"
pg_restore -U postgres -d crolas -1 C:\Ruta\backup_jarb.dump
```

---

## 4. Compilación y Despliegue del Sistema

### 4.1 Compilación
En tu entorno de desarrollo local, ejecuta desde la carpeta raíz:
```powershell
dotnet publish ApiFacturas\ApiFacturas.csproj -c Release -o C:\PublicacionJARB
```

### 4.2 Copia de Archivos
1. Copia el directorio completo **`C:\PublicacionJARB`** al servidor `.90` (por ejemplo, en la ruta definitiva `C:\Apps\SistemaJARB`).
2. Configura los accesos y credenciales dentro del archivo `appsettings.json` en producción:
```json
{
  "ConnectionStrings": {
    "PostgreSQL": "Host=localhost;Database=crolas;Username=postgres;Password=PASSWORD_POSTGRES",
    "SqlServer": "Server=SERVIDORJARB\\JARBSQLSERVER;Database=jarb;User Id=USUARIO_SQL;Password=PASSWORD_SQL;TrustServerCertificate=True"
  },
  "OpenAISettings": {
    "ApiKey": "sk-PROD-API-KEY",
    "Model": "gpt-4-turbo"
  },
  "NetworkSettings": {
    "User": "daniel.guevara",
    "Password": "PASSWORD_RED"
  },
  "Testing": {
    "DryRun": false
  }
}
```

---

## 5. Instalación del Servicio de Windows
En el servidor de producción `.90`, abre PowerShell como administrador y ejecuta:

1.  **Crear el Servicio**:
    ```powershell
    sc.exe create SistemaJARB binPath= "C:\Apps\SistemaJARB\ApiFacturas.exe --contentRoot C:\Apps\SistemaJARB" start= auto DisplayName= "Sistema JARB - Auditoria IA"
    ```
2.  **Configurar Resiliencia**:
    ```powershell
    # Si el servicio falla, se reiniciará automáticamente
    sc.exe failure SistemaJARB reset= 86400 actions= restart/5000/restart/10000/restart/30000
    ```
3.  **Iniciar el Servicio**:
    ```powershell
    sc.exe start SistemaJARB
    ```

---

## 6. Apertura de Red (Firewall)
Si requieres que otros computadores de la red local del hospital accedan al dashboard, abre el puerto HTTP de la aplicación:
```powershell
New-NetFirewallRule -DisplayName "SistemaJARB Web Access" -Direction Inbound -LocalPort 5117 -Protocol TCP -Action Allow
```
Ahora los auditores podrán ingresar desde sus computadores navegando a `http://192.168.0.90:5117`.
