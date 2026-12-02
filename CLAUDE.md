# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Herramienta interna para monitorear websites de clientes y alertar caídas por Telegram. Diseño: `docs/superpowers/specs/2026-12-01-monitorapp-v1-design.md`. Despliegue: `docs/deploy/windows-server.md`.

## Comandos

```bash
# .NET (desde la raíz)
dotnet build
dotnet test                                                   # requiere MONITORAPP_TEST_DB
dotnet test --filter "FullyQualifiedName~MonitorEvaluatorTests"   # un test/clase
ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/MonitorApp.Api --no-launch-profile   # http://localhost:5080

# Migraciones EF Core
dotnet ef migrations add <Nombre> -p src/MonitorApp.Infrastructure -s src/MonitorApp.Api -o Data/Migrations

# Angular (src/MonitorApp.Web)
npm ci
npm start                      # ng serve con proxy /api → localhost:5080
npx ng test --watch=false      # Vitest
npx ng build                   # sale a src/MonitorApp.Api/wwwroot (git-ignored)

# Script de despliegue (prueba local con stubs)
powershell -NoProfile -ExecutionPolicy Bypass -File deploy/test-deploy.ps1
```

`MONITORAPP_TEST_DB` = cadena a un Postgres con `CREATEDB` (local: `Host=localhost;Port=5432;Database=postgres;Username=monitorapp_dev;Password=dev123`). Cada clase de test crea y borra su propia BD `monitorapp_test_<guid>` (`tests/MonitorApp.Tests/Support/TestDatabase.cs`); en Windows también se lee la variable de usuario sin reiniciar la terminal. `appsettings.Development.json` apunta a la BD `monitorapp_dev` y siembra el admin `admin@local.test` / `Admin123!`.

## Arquitectura

Un solo proceso ASP.NET Core (.NET 10) que corre como **Windows Service** detrás de IIS (proxy inverso HTTPS en `monitor.rtres.net`; pool `monitor.rtres.net`). La app y el `web.config` del proxy (`deploy/web.config`, va en el paquete; `IsTransformWebConfigDisabled` evita el del SDK) comparten la carpeta del sitio `D:\IISSites\monitor.rtres.net`; `deploy.ps1` reemplaza su contenido sin mover la carpeta. Sirve la API, el build de Angular (`wwwroot`, con fallback SPA) y los servicios en segundo plano.

- `MonitorApp.Core` — dominio puro sin dependencias: entidades (`SiteMonitor` — no `Monitor`, choca con `System.Threading.Monitor`), `MonitorEvaluator` (máquina de estados), `UptimeCalculator`, `AlertFormatter`, interfaces `ISiteChecker`/`INotifier`.
- `MonitorApp.Infrastructure` — EF Core/Npgsql (`AppDbContext` = Identity + dominio), chequeo HTTP, Telegram, hosted services. `AddInfrastructure()` registra todo menos los workers; `AddMonitoringWorkers()` registra `CheckScheduler` y `DailyMaintenanceService` (se omite con `Monitoring:EnableWorkers=false`, como en los tests de API).
- `MonitorApp.Api` — Minimal APIs en `Endpoints/`, cookie auth de Identity (fallback policy: todo requiere login salvo `/api/auth/login`, `/health` y archivos estáticos; `/api/*` devuelve 401, no redirect). Aplica migraciones y siembra el admin al arrancar.
- `MonitorApp.Web` — Angular 21 standalone + signals + Angular Material; `provideCharts` vive en el componente de detalle para no inflar el bundle inicial.

### Flujo de un chequeo

`CheckScheduler` (cada `PollSeconds`) → monitores con `NextCheckAt <= now` y no pausados → `CheckProcessor` (un scope DI por monitor, en paralelo hasta `MaxConcurrency`) → `ISiteChecker` → guarda `Check` → `MonitorEvaluator.Evaluate` decide estado/transición/próximo chequeo → abre o cierra `Incident` → `AlertDispatcher.Enqueue` (cola en memoria, reintentos 5 s/30 s/2 min) → `TelegramNotifier`.

Reglas clave (no cambiarlas sin revisar el spec):
- Up = 2xx/3xx tras redirecciones dentro del timeout. Un fallo → reintento a 30 s; **2 fallos seguidos** → Down + alerta. El incidente arranca en el primer fallo de la racha.
- El estado vive en BD, así que tras un reinicio no se re-alerta una caída ya conocida.
- Pausar un monitor caído cierra el incidente **sin** alerta de recuperación.
- Cancelación por apagado se propaga (no se registra como caída).
- Todas las fechas en UTC; Telegram usa `Monitoring:DisplayTimeZone`, el panel la hora del navegador.
- `DailyMaintenance` es idempotente: resume días UTC completos en `DailySummaries` y borra `Checks` más viejos que `RetentionDays` (90).

## Convenciones

- `TreatWarningsAsErrors` y `Nullable` activos en toda la solución (`Directory.Build.props`).
- Paquetes Microsoft/EF fijados a 10.x: las últimas versiones exigen net11.
- Tiempo vía `TimeProvider` (tests con `FakeTimeProvider`).
- `src/MonitorApp.Web/.npmrc` usa `legacy-peer-deps=true` (bug de npm 11.2).
- Textos de UI y mensajes en español.

## Despliegue

`.github/workflows/deploy.yml`: build + tests (Postgres de servicio) en cada push; en `main` publica `win-x64`, copia el zip por SCP y ejecuta `deploy/deploy.ps1` por SSH (detiene servicio, respalda, extrae, conserva `appsettings.Production.json` y `logs`, espera `/health`, rollback si falla). `deploy.ps1` debe quedar en ASCII (PowerShell 5.1). Secretos solo en `appsettings.Production.json` del servidor y en GitHub Secrets.

## Seguimiento

Tareas y backlog en el tablero kanban local (skill `kanban-cli`), proyecto **MonitorApp**.
