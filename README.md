# MonitorApp

Monitoreo de los websites de nuestros clientes: revisa cada sitio cada pocos minutos, avisa por **Telegram** cuando uno se cae y cuando vuelve, y muestra uptime, tiempos de respuesta e historial de caídas en un panel web.

**Stack:** .NET 10 (ASP.NET Core, EF Core, PostgreSQL) · Angular 21 · Telegram Bot API · Windows Server 2022 + IIS · GitHub Actions.

## Correr en local

Requisitos: .NET SDK 10, Node 22, PostgreSQL.

```powershell
# 1. BD de desarrollo (una vez)
& "C:\Program Files\PostgreSQL\18\bin\psql.exe" -U postgres -h localhost -c "CREATE ROLE monitorapp_dev LOGIN CREATEDB PASSWORD 'dev123';" -c "CREATE DATABASE monitorapp_dev OWNER monitorapp_dev ENCODING 'UTF8';"
setx MONITORAPP_TEST_DB "Host=localhost;Port=5432;Database=postgres;Username=monitorapp_dev;Password=dev123"

# 2. API (http://localhost:5080) — login: admin@local.test / Admin123!
$env:ASPNETCORE_ENVIRONMENT="Development"; dotnet run --project src/MonitorApp.Api --no-launch-profile

# 3. Panel en modo desarrollo (http://localhost:4200)
cd src/MonitorApp.Web; npm ci; npm start
```

Para probar alertas en local, agregar `Telegram:BotToken` y `Telegram:ChatId` en `src/MonitorApp.Api/appsettings.Development.json` (sin commitearlos).

Tests: `dotnet test` y `npx ng test --watch=false` (en `src/MonitorApp.Web`).

## Despliegue

Ver [docs/deploy/windows-server.md](docs/deploy/windows-server.md). Cada push a `main` compila, prueba y despliega al VPS.

## Backlog

- Usuarios de equipo (varios logins, roles)
- Acceso de clientes a sus reportes
- Página pública de estado por cliente
- Alertas por WhatsApp (WhatsApp Business API)
- Reportes periódicos (email/PDF mensual)
- Chequeo por palabra clave y vencimiento de SSL
- Chequeo ping/puerto
- Chequeo desde varias ubicaciones
- Heartbeat externo del propio VPS
- Actualización en vivo del panel (SignalR)
