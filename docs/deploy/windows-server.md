# Despliegue en Windows Server 2022

Pasos **únicos** para preparar el VPS. Después, cada push a `main` despliega solo (`.github/workflows/deploy.yml`).

Rutas usadas: app en `C:\apps\MonitorApp`, paquetes en `C:\apps\MonitorApp-deploy`, Kestrel en `http://localhost:5080`.
Todos los comandos van en **PowerShell como Administrador**.

## 1. Base de datos (Postgres ya instalado)

```powershell
& "C:\Program Files\PostgreSQL\<version>\bin\psql.exe" -U postgres -h localhost
```
```sql
CREATE ROLE monitorapp LOGIN PASSWORD 'CAMBIA_ESTA_CLAVE';
CREATE DATABASE monitorapp OWNER monitorapp ENCODING 'UTF8';
\q
```
Las tablas se crean solas al primer arranque (migraciones automáticas).

## 2. Runtime de .NET

Instalar el **ASP.NET Core Runtime 10 – Hosting Bundle** desde https://dotnet.microsoft.com/download/dotnet/10.0 y verificar:
```powershell
dotnet --list-runtimes   # debe listar Microsoft.AspNetCore.App 10.x
```

## 3. Bot de Telegram

1. En Telegram, hablar con **@BotFather** → `/newbot` → guardar el **token**.
2. Crear un grupo (p. ej. "Alertas MonitorApp"), agregar al bot y a tu equipo, y escribir cualquier mensaje.
3. Obtener el `chat_id` del grupo (empieza con `-100…`):
   ```powershell
   (Invoke-RestMethod "https://api.telegram.org/bot<TOKEN>/getUpdates").result.message.chat | Select-Object id, title -Unique
   ```

## 4. Carpeta y configuración

```powershell
New-Item -ItemType Directory -Force C:\apps\MonitorApp, C:\apps\MonitorApp-deploy
```
Crear `C:\apps\MonitorApp\appsettings.Production.json` a partir de `deploy/appsettings.Production.example.json`
(cadena de conexión, usuario admin inicial, token y chat de Telegram, zona horaria; `SA Pacific Standard Time` = Lima/Bogotá UTC-5).
Este archivo **nunca** se sobrescribe en los despliegues.

## 5. Servicio de Windows

```powershell
sc.exe create MonitorApp binPath= "C:\apps\MonitorApp\MonitorApp.Api.exe" start= delayed-auto obj= "NT SERVICE\MonitorApp"
sc.exe description MonitorApp "MonitorApp - monitoreo de sitios de clientes"
sc.exe failure MonitorApp reset= 86400 actions= restart/5000/restart/5000/restart/5000
# Entorno Production para el servicio
New-ItemProperty -Path HKLM:\SYSTEM\CurrentControlSet\Services\MonitorApp -Name Environment -PropertyType MultiString -Value "ASPNETCORE_ENVIRONMENT=Production" -Force
# Permisos de la cuenta virtual del servicio (lectura de la app, escritura de logs)
icacls C:\apps\MonitorApp /grant "NT SERVICE\MonitorApp:(OI)(CI)M"
```
El servicio se inicia en el primer despliegue. Para probarlo antes a mano, descomprimir un paquete en `C:\apps\MonitorApp` y `Start-Service MonitorApp`; luego `Invoke-WebRequest http://localhost:5080/health`.

Logs: `C:\apps\MonitorApp\logs\monitorapp-AAAAMMDD.log`.

## 6. IIS como proxy inverso (subdominio)

1. Instalar **URL Rewrite** (https://www.iis.net/downloads/microsoft/url-rewrite) y **Application Request Routing 3.0** (https://www.iis.net/downloads/microsoft/application-request-routing).
2. Habilitar el proxy de ARR y preservar el Host original:
   ```powershell
   & "$env:windir\system32\inetsrv\appcmd.exe" set config -section:system.webServer/proxy /enabled:"True" /preserveHostHeader:"True" /commit:apphost
   ```
3. Sitio `monitor.rtres.net` (carpeta `D:\IISSites\monitor.rtres.net`, pool `monitor.rtres.net`). La carpeta solo lleva el `web.config` del proxy: la app vive en `C:\apps\MonitorApp`.
   ```powershell
   Import-Module WebAdministration
   # Respaldar un web.config previo si existe
   if (Test-Path D:\IISSites\monitor.rtres.net\web.config) { Copy-Item D:\IISSites\monitor.rtres.net\web.config D:\IISSites\monitor.rtres.net\web.config.bak }
   Copy-Item <repo>\deploy\web.config D:\IISSites\monitor.rtres.net\web.config
   # El pool no ejecuta .NET: solo hace de proxy
   Set-ItemProperty IIS:\AppPools\monitor.rtres.net -Name managedRuntimeVersion -Value ''
   # Solo si el sitio aún no existe:
   # New-Website -Name "monitor.rtres.net" -PhysicalPath D:\IISSites\monitor.rtres.net -ApplicationPool "monitor.rtres.net" -HostHeader "monitor.rtres.net" -Port 80
   # New-WebBinding -Name "monitor.rtres.net" -Protocol https -Port 443 -HostHeader "monitor.rtres.net" -SslFlags 1
   ```
4. Asignar el certificado TLS del subdominio al binding 443 (IIS Manager → Sitio → Enlaces → https → certificado; o win-acme si aún no hay certificado).
5. Permitir la variable `HTTP_X_FORWARDED_PROTO` a nivel servidor (en `web.config` del sitio da 500.19):
   ```powershell
   & "$env:windir\system32\inetsrv\appcmd.exe" set config -section:system.webServer/rewrite/allowedServerVariables /+"[name='HTTP_X_FORWARDED_PROTO']" /commit:apphost
   ```
   El despliegue **no** copia este `web.config`: solo se instala una vez (o cuando cambie).
6. **No** abrir el puerto 5080 en el firewall: solo IIS lo usa, desde localhost.

## 7. OpenSSH para GitHub Actions

```powershell
Add-WindowsCapability -Online -Name OpenSSH.Server~~~~0.0.1.0
Set-Service sshd -StartupType Automatic; Start-Service sshd
```
En tu PC, generar una llave **solo para despliegues**:
```powershell
ssh-keygen -t ed25519 -f $HOME\.ssh\monitorapp_deploy -C "github-actions-monitorapp" -N '""'
```
En el VPS, autorizar la llave pública (usuario administrador → archivo compartido de administradores):
```powershell
Add-Content C:\ProgramData\ssh\administrators_authorized_keys "<contenido de monitorapp_deploy.pub>"
icacls C:\ProgramData\ssh\administrators_authorized_keys /inheritance:r /grant "Administrators:F" /grant "SYSTEM:F"
```
El workflow acepta la llave del servidor en cada conexión (`StrictHostKeyChecking=accept-new` en un runner nuevo), no usa `known_hosts`. Probar la llave desde tu PC (con el `ssh` de Git, el de Windows no soporta el KEX del servidor):
```powershell
& "C:\Program Files\Git\usr\bin\ssh.exe" -i $HOME/.ssh/monitorapp_deploy <usuario>@<ip-del-vps> "ver"
```

## 8. Secrets en GitHub

Repo → *Settings → Environments → New environment* `production` → *Environment secrets*:

| Secret | Valor |
|---|---|
| `DEPLOY_HOST` | IP o host del VPS |
| `DEPLOY_USER` | usuario Windows (administrador) |
| `DEPLOY_PORT` | `22` (opcional) |
| `DEPLOY_SSH_KEY` | contenido de `monitorapp_deploy` (llave **privada**) |
## 9. Verificación

1. Push a `main` → el job `deploy` debe terminar en verde.
2. `https://monitor.rtres.net/health` → `Healthy`.
3. Ingresar con el admin de `appsettings.Production.json`, crear un cliente y un monitor a una URL que falle (p. ej. `https://httpbin.org/status/500`) → en ~1 min debe llegar la alerta 🔴 a Telegram. Pausarlo o eliminarlo después.

## Rollback manual

`deploy.ps1` ya restaura solo si `/health` falla. Para volver atrás a mano:
```powershell
Stop-Service MonitorApp
Remove-Item C:\apps\MonitorApp -Recurse -Force
Rename-Item C:\apps\MonitorApp.bak MonitorApp
Start-Service MonitorApp
```
