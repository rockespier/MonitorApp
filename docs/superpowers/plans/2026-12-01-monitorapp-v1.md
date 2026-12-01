# MonitorApp v1 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Monitor interno de websites de clientes con alertas Telegram, panel Angular y despliegue automático a Windows Server 2022.

**Architecture:** Un solo proceso ASP.NET Core (.NET 10) corriendo como Windows Service: expone API REST, sirve el build de Angular y hospeda un `BackgroundService` que ejecuta los chequeos. Lógica de estado pura en `Core`, EF Core + Npgsql en `Infrastructure`. IIS existente hace de proxy inverso HTTPS en el subdominio.

**Tech Stack:** .NET 10, ASP.NET Core, EF Core 10 + Npgsql, ASP.NET Core Identity (cookie), xUnit + `Microsoft.Extensions.TimeProvider.Testing`, Angular 22 (standalone, signals) + Angular Material + ng2-charts, GitHub Actions, PowerShell.

**Spec:** `docs/superpowers/specs/2026-12-01-monitorapp-v1-design.md`

## Global Constraints

- Target `net10.0`; Angular CLI 22 (verificar que Node local cumpla el mínimo de `ng version`; si no, actualizar Node).
- PostgreSQL. Tests de integración usan la variable de entorno `MONITORAPP_TEST_DB` (cadena de conexión a un Postgres local/CI; cada corrida crea y borra una BD `monitorapp_test_<guid>`).
- Todas las fechas se guardan en UTC (`DateTimeOffset`/`timestamptz`). El panel muestra hora local del navegador. Telegram usa `Monitoring:DisplayTimeZone` (id de zona Windows, default `UTC`).
- Intervalo de monitor: 1–1440 min, default 5. Timeout: 1–60 s, default 30, y menor que el intervalo.
- Up = respuesta 2xx/3xx (tras seguir redirecciones) dentro del timeout. Todo lo demás = fallo.
- Confirmación: 1er fallo → reintento a los 30 s; 2 fallos consecutivos → Down + alerta.
- Retención: tabla `Checks` 90 días; `DailySummaries` indefinido.
- Kestrel escucha solo `http://localhost:5080`. Health en `GET /health` (anónimo).
- Secretos solo en `appsettings.Production.json` en el servidor o en GitHub Secrets; nunca en el repo.
- Sin marca, nombres ni look de UptimeRobot.

## Review Focus

- **Certificado SSL inválido/vencido** en el sitio: debe contar como fallo con causa legible ("Error SSL: ..."), no tumbar el chequeo. → test en Task 3.
- **DNS inexistente / conexión rechazada / timeout**: fallo con causa legible distinta para cada uno. → tests en Task 3.
- **Telegram caído o token inválido**: los chequeos siguen; la alerta se reintenta (5 s, 30 s, 2 min) y luego se registra en log. → test en Task 4.
- **Reinicio de la app con un monitor en Down**: no se re-alerta la caída; el incidente abierto se cierra al recuperarse. → test en Task 5.
- **Pausar un monitor que está Down**: el incidente se cierra sin enviar alerta de recuperación y el estado pasa a Paused. → test en Task 7.

---

### Task 1: Solución y lógica de estado (Core)

**Files:**
- Create: `MonitorApp.sln`, `src/MonitorApp.Core/MonitorApp.Core.csproj`, `src/MonitorApp.Infrastructure/...csproj`, `src/MonitorApp.Api/...csproj`, `tests/MonitorApp.Tests/...csproj`, `.gitignore` (dotnet + node), `Directory.Build.props` (`Nullable` enable, `TreatWarningsAsErrors` true)
- Create: `src/MonitorApp.Core/Domain/{Client,Monitor,Check,Incident,DailySummary,MonitorStatus}.cs`
- Create: `src/MonitorApp.Core/Monitoring/MonitorEvaluator.cs`, `src/MonitorApp.Core/Monitoring/UptimeCalculator.cs`
- Test: `tests/MonitorApp.Tests/Core/MonitorEvaluatorTests.cs`, `tests/MonitorApp.Tests/Core/UptimeCalculatorTests.cs`

**Interfaces:**
- Produces:
  - `enum MonitorStatus { Pending, Up, Down, Paused }`
  - `Client { Guid Id; string Name; string? Contact; string? Notes; List<Monitor> Monitors }`
  - `Monitor { Guid Id; Guid ClientId; Client Client; string Name; string Url; int IntervalMinutes; int TimeoutSeconds; MonitorStatus Status; int ConsecutiveFailures; DateTimeOffset? LastCheckedAt; DateTimeOffset NextCheckAt; DateTimeOffset CreatedAt }`
  - `Check { long Id; Guid MonitorId; DateTimeOffset CheckedAt; bool Success; int? StatusCode; int ResponseTimeMs; string? Error }`
  - `Incident { Guid Id; Guid MonitorId; DateTimeOffset StartedAt; DateTimeOffset? EndedAt; string Cause }` (duración calculada)
  - `DailySummary { Guid MonitorId; DateOnly Date; decimal UptimePercent; int AvgResponseMs }` (PK compuesta)
  - `enum StatusTransition { None, WentDown, Recovered }`
  - `record MonitorEvaluation(MonitorStatus NewStatus, int ConsecutiveFailures, StatusTransition Transition, TimeSpan NextCheckIn)`
  - `static MonitorEvaluation MonitorEvaluator.Evaluate(MonitorStatus current, int consecutiveFailures, bool success, TimeSpan interval)`
  - `static decimal UptimeCalculator.Calculate(IEnumerable<(DateTimeOffset Start, DateTimeOffset? End)> incidents, DateTimeOffset from, DateTimeOffset to)` — porcentaje 0–100 redondeado a 2 decimales; incidentes abiertos cuentan hasta `to`; se recortan a `[from,to]`; solapes no se cuentan doble.

- [ ] **Step 1: Crear solución y proyectos** (`dotnet new sln`, `classlib` x2, `web` para Api, `xunit` para Tests; referencias Api→Infrastructure→Core, Tests→todos). Run `dotnet build` → Build succeeded.
- [ ] **Step 2: Tests fallidos de `MonitorEvaluator`**

```csharp
[Theory]
// current, failures, success → newStatus, newFailures, transition, nextCheckIn(min; 0.5 = 30s)
[InlineData(Pending, 0, true,  Up,      0, None,      5)]
[InlineData(Up,      0, true,  Up,      0, None,      5)]
[InlineData(Up,      0, false, Up,      1, None,      0.5)]
[InlineData(Up,      1, false, Down,    2, WentDown,  5)]
[InlineData(Pending, 1, false, Down,    2, WentDown,  5)]
[InlineData(Down,    2, false, Down,    3, None,      5)]
[InlineData(Down,    3, true,  Up,      0, Recovered, 5)]
[InlineData(Up,      1, true,  Up,      0, None,      5)]
public void Evaluate_applies_confirmation_rules(...) // interval = 5 min
```

- [ ] **Step 3: Tests fallidos de `UptimeCalculator`** — ventana 24 h sin incidentes → `100.00`; un incidente de 1 h dentro → `95.83`; incidente iniciado antes de `from` y cerrado 30 min después de `from` → cuenta 30 min (`97.92`); incidente abierto desde 2 h antes de `to` → `91.67`; dos incidentes solapados 10:00–11:00 y 10:30–11:30 → cuenta 90 min (`93.75`).
- [ ] **Step 4: Run** `dotnet test` → FAIL (tipos no existen).
- [ ] **Step 5: Implementar entidades, `MonitorEvaluator` y `UptimeCalculator`.**
- [ ] **Step 6: Run** `dotnet test` → PASS.
- [ ] **Step 7: Commit** `feat(core): entidades y reglas de estado/uptime`

---

### Task 2: Persistencia (EF Core + Identity)

**Files:**
- Create: `src/MonitorApp.Infrastructure/Data/AppDbContext.cs` (hereda `IdentityDbContext<IdentityUser>`), `Data/Configurations/*.cs`, `Data/Migrations/*`
- Create: `src/MonitorApp.Infrastructure/DependencyInjection.cs`
- Create: `tests/MonitorApp.Tests/Support/TestDatabase.cs`
- Test: `tests/MonitorApp.Tests/Infrastructure/AppDbContextTests.cs`

**Interfaces:**
- Consumes: entidades de Task 1.
- Produces:
  - `AppDbContext` con `DbSet<Client> Clients, Monitor Monitors, Check Checks, Incident Incidents, DailySummary DailySummaries`
  - `IServiceCollection AddInfrastructure(this IServiceCollection s, IConfiguration c)` — lee `ConnectionStrings:Default`.
  - `TestDatabase : IAsyncLifetime` — crea BD única desde `MONITORAPP_TEST_DB`, aplica migraciones, `AppDbContext CreateContext()`, borra al final. Si la variable no existe, el test falla con mensaje claro.

- [ ] **Step 1: Test fallido** — guardar Client con Monitor, Check, Incident abierto y DailySummary; releer en otro contexto y comprobar valores y que `Monitor.Url` tenga máx. 2048 chars, `Client.Name` único (insertar duplicado lanza `DbUpdateException`).
- [ ] **Step 2: Run** `dotnet test --filter AppDbContextTests` → FAIL.
- [ ] **Step 3: Implementar contexto y configuraciones.** Índices: `Monitors(NextCheckAt)` filtrado `Status <> Paused`, `Checks(MonitorId, CheckedAt)`, `Incidents(MonitorId, StartedAt)`. Borrado de Client restringido si tiene monitores; borrado de Monitor en cascada a Checks/Incidents/DailySummaries.
- [ ] **Step 4: Migración inicial** `dotnet ef migrations add Initial -p src/MonitorApp.Infrastructure -s src/MonitorApp.Api -o Data/Migrations`.
- [ ] **Step 5: Run** `dotnet test` → PASS.
- [ ] **Step 6: Commit** `feat(infra): AppDbContext, Identity y migración inicial`

---

### Task 3: Chequeo HTTP

**Files:**
- Create: `src/MonitorApp.Core/Monitoring/ISiteChecker.cs`, `src/MonitorApp.Infrastructure/Checking/HttpSiteChecker.cs`
- Test: `tests/MonitorApp.Tests/Infrastructure/HttpSiteCheckerTests.cs`

**Interfaces:**
- Produces:
  - `record SiteCheckResult(bool Success, int? StatusCode, int ResponseTimeMs, string? Error)`
  - `interface ISiteChecker { Task<SiteCheckResult> CheckAsync(string url, TimeSpan timeout, CancellationToken ct); }`
  - `HttpSiteChecker(IHttpClientFactory factory)` usando cliente nombrado `"checker"` (GET, `AllowAutoRedirect`, `MaxAutomaticRedirections = 10`, User-Agent `MonitorApp/1.0`, sin caché). Registrado en `AddInfrastructure`.

- [ ] **Step 1: Tests fallidos** con `HttpMessageHandler` falso:
  - 200 → `Success=true, StatusCode=200`.
  - 301 resuelto en 200 → éxito (handler devuelve 200 final).
  - 500 → `Success=false, StatusCode=500, Error="HTTP 500"`.
  - Handler que demora más que timeout 1 s → `Success=false, Error="Timeout (1 s)"`.
  - `HttpRequestException` con `SocketError.HostNotFound` → `Error="DNS: host no encontrado"`.
  - `SocketError.ConnectionRefused` → `Error="Conexión rechazada"`.
  - `HttpRequestException` con inner `AuthenticationException` → `Error` empieza con `"Error SSL: "`.
  - Cualquier otra excepción → `Error` = mensaje de la excepción; nunca lanza.
- [ ] **Step 2: Run** → FAIL.
- [ ] **Step 3: Implementar** (`Stopwatch` para tiempo; timeout con `CancellationTokenSource` enlazado, distinguiendo cancelación externa de timeout).
- [ ] **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(infra): chequeo HTTP con causas legibles`

---

### Task 4: Alertas Telegram

**Files:**
- Create: `src/MonitorApp.Core/Alerts/{AlertMessage.cs,INotifier.cs,AlertFormatter.cs}`
- Create: `src/MonitorApp.Infrastructure/Alerts/{TelegramOptions.cs,TelegramNotifier.cs,AlertDispatcher.cs}`
- Test: `tests/MonitorApp.Tests/Core/AlertFormatterTests.cs`, `tests/MonitorApp.Tests/Infrastructure/{TelegramNotifierTests.cs,AlertDispatcherTests.cs}`

**Interfaces:**
- Produces:
  - `record AlertMessage(StatusTransition Kind, string ClientName, string MonitorName, string Url, string? Cause, DateTimeOffset At, TimeSpan? Duration)`
  - `interface INotifier { Task SendAsync(AlertMessage m, CancellationToken ct); }` (lanza si falla)
  - `static string AlertFormatter.Format(AlertMessage m, TimeZoneInfo tz)` y `static string AlertFormatter.FormatDuration(TimeSpan d)`
  - `TelegramOptions { string BotToken; string ChatId }` sección `Telegram`
  - `TelegramNotifier(HttpClient, IOptions<TelegramOptions>)` — `POST https://api.telegram.org/bot{token}/sendMessage` JSON `{chat_id, text, parse_mode:"HTML", disable_web_page_preview:true}`; no-2xx → `InvalidOperationException`.
  - `AlertDispatcher : BackgroundService` con `void Enqueue(AlertMessage m)` (`Channel<AlertMessage>` sin límite); reintentos con delays `[5s, 30s, 2min]` vía `TimeProvider`; tras agotar, `LogError`. Singleton registrado también como hosted service.

- [ ] **Step 1: Tests fallidos de formato** (texto exacto, valores HTML-escapados):

```
🔴 <b>CAÍDO</b> — Acme / Web principal
https://acme.com
Causa: HTTP 500
Desde: 2026-12-01 14:05
```
```
🟢 <b>RECUPERADO</b> — Acme / Web principal
https://acme.com
Duración: 1h 05m
```
  `FormatDuration`: 45 s → `"45s"`, 200 s → `"3m 20s"`, 65 min → `"1h 05m"`, 52 h → `"2d 4h"`. Hora formateada `yyyy-MM-dd HH:mm` en `tz`. Nombre `"A&B"` → `"A&amp;B"`.
- [ ] **Step 2: Tests fallidos de `TelegramNotifier`** (handler falso): verifica URL con token, cuerpo JSON con `chat_id` y `parse_mode`; respuesta 401 → lanza.
- [ ] **Step 3: Tests fallidos de `AlertDispatcher`** con `FakeTimeProvider` y `INotifier` falso que falla 2 veces y luego funciona → se envía 1 vez tras avanzar 5 s y 30 s; notifier que falla siempre → 4 intentos y un log de error; un mensaje fallando no bloquea el siguiente en cola indefinidamente (el siguiente se envía tras agotar reintentos del primero).
- [ ] **Step 4: Run** → FAIL. **Step 5: Implementar.** **Step 6: Run** → PASS.
- [ ] **Step 7: Commit** `feat(alerts): notificador Telegram con reintentos`

---

### Task 5: Motor de chequeo

**Files:**
- Create: `src/MonitorApp.Infrastructure/Checking/{CheckProcessor.cs,CheckScheduler.cs,MonitoringOptions.cs}`
- Test: `tests/MonitorApp.Tests/Infrastructure/CheckProcessorTests.cs`

**Interfaces:**
- Consumes: `MonitorEvaluator`, `ISiteChecker`, `AlertDispatcher.Enqueue`, `AppDbContext`, `TimeProvider`.
- Produces:
  - `MonitoringOptions { int PollSeconds = 10; int MaxConcurrency = 20; string DisplayTimeZone = "UTC"; int RetentionDays = 90 }` sección `Monitoring`
  - `CheckProcessor(AppDbContext db, ISiteChecker checker, AlertDispatcher alerts, TimeProvider time)` con `Task ProcessAsync(Guid monitorId, CancellationToken ct)`: carga monitor+cliente, chequea, guarda `Check`, aplica `Evaluate`, actualiza `Status/ConsecutiveFailures/LastCheckedAt/NextCheckAt`; `WentDown` → crea `Incident(StartedAt = fecha del primer fallo de la racha, Cause = error)` + alerta; `Recovered` → cierra incidente abierto + alerta con duración. Ignora monitores pausados.
  - `CheckScheduler : BackgroundService` — cada `PollSeconds` consulta ids con `Status != Paused && NextCheckAt <= now`, los procesa con `Parallel.ForEachAsync(MaxDegreeOfParallelism = MaxConcurrency)`, cada uno en su propio scope DI. Excepciones por monitor se registran y no detienen el bucle.

- [ ] **Step 1: Tests fallidos** (`TestDatabase`, checker y dispatcher espiados, `FakeTimeProvider`):
  - Monitor Up + 1 fallo → sigue Up, `NextCheckAt = now+30s`, sin incidente ni alerta.
  - 2 fallos seguidos → Down, 1 incidente abierto con `StartedAt` = hora del primer fallo, 1 alerta `WentDown`.
  - Down + éxito → Up, incidente cerrado, alerta `Recovered` con `Duration = EndedAt - StartedAt`.
  - **Reinicio**: monitor ya Down en BD con incidente abierto, nuevo `CheckProcessor` + fallo → sin nueva alerta ni incidente; luego éxito → cierra ese incidente.
  - Cada chequeo inserta una fila en `Checks`.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implementar.** **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(checking): procesador y planificador de chequeos`

---

### Task 6: Mantenimiento diario (resúmenes + retención)

**Files:**
- Create: `src/MonitorApp.Infrastructure/Checking/DailyMaintenance.cs`, `DailyMaintenanceService.cs`
- Test: `tests/MonitorApp.Tests/Infrastructure/DailyMaintenanceTests.cs`

**Interfaces:**
- Produces:
  - `DailyMaintenance(AppDbContext, TimeProvider, IOptions<MonitoringOptions>)` con `Task RunAsync(CancellationToken ct)`: para cada día UTC completo sin `DailySummary` desde el último resumen (o desde `CreatedAt`) hasta ayer, crea resumen (`UptimeCalculator` sobre incidentes; `AvgResponseMs` = promedio de Checks exitosos, 0 si no hay); luego borra `Checks` con `CheckedAt < now - RetentionDays`.
  - `DailyMaintenanceService : BackgroundService` — ejecuta `RunAsync` al arrancar y luego cada hora (idempotente).

- [ ] **Step 1: Tests fallidos**: monitor creado anteayer a las 00:00 UTC con incidente de 1 h ayer → 2 resúmenes nuevos completos (anteayer 100.00, ayer 95.83), no crea el de hoy; segunda ejecución no duplica; Check de hace 91 días borrado, de hace 89 se conserva.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implementar.** **Step 4: Run** → PASS.
- [ ] **Step 5: Commit** `feat(checking): resúmenes diarios y retención`

---

### Task 7: API, auth y hosting

**Files:**
- Create: `src/MonitorApp.Api/Program.cs`, `Endpoints/{AuthEndpoints,ClientEndpoints,MonitorEndpoints}.cs`, `Contracts/*.cs`, `Auth/AdminSeeder.cs`, `appsettings.json`, `appsettings.Development.json`
- Test: `tests/MonitorApp.Tests/Api/{ApiFactory.cs,AuthTests.cs,ClientEndpointsTests.cs,MonitorEndpointsTests.cs}`

**Interfaces:**
- Consumes: todo lo anterior.
- Produces (Minimal APIs, JSON camelCase; todo bajo `/api` requiere auth salvo login):
  - `POST /api/auth/login {email,password}` → 200 + cookie / 401; `POST /api/auth/logout`; `GET /api/auth/me` → `{email}` / 401 (sin redirect para `/api`).
  - `GET /api/clients` → `ClientDto[] {id,name,contact,notes,monitorCount}`; `POST`, `PUT /{id}`; `DELETE /{id}` → 409 si tiene monitores.
  - `GET /api/monitors` → `MonitorSummaryDto[] {id,clientId,clientName,name,url,status,uptime24h,lastResponseMs,lastCheckedAt}`.
  - `POST /api/monitors`, `PUT /api/monitors/{id}` body `{clientId,name,url,intervalMinutes,timeoutSeconds}` → validación de Global Constraints, 400 con `ValidationProblem`; al crear: `Status=Pending, NextCheckAt=now`; cambiar URL reinicia `ConsecutiveFailures`.
  - `GET /api/monitors/{id}` → `MonitorDetailDto {…summary, intervalMinutes, timeoutSeconds, uptime7d, uptime30d}` (uptime desde incidentes + ventana recortada a `CreatedAt`).
  - `GET /api/monitors/{id}/response-times?hours=24` (1–720) → `[{at,ms,success}]`.
  - `GET /api/monitors/{id}/incidents?take=50` → `[{id,startedAt,endedAt,durationSeconds,cause}]` desc.
  - `POST /api/monitors/{id}/pause` → `Status=Paused`, cierra incidente abierto **sin** alerta; `POST /{id}/resume` → `Pending`, `ConsecutiveFailures=0`, `NextCheckAt=now`.
  - `DELETE /api/monitors/{id}`.
  - `GET /health` → 200 `Healthy` (incluye check de BD).
  - `AdminSeeder`: si no hay usuarios, crea `Admin:Email`/`Admin:Password` de config.
  - `Program.cs`: `UseWindowsService()`, Kestrel `http://localhost:5080` (config `Urls`), `UseForwardedHeaders` (XForwardedFor+Proto, KnownProxies loopback), `Database.Migrate()` al arranque, `UseDefaultFiles/UseStaticFiles`, `MapFallbackToFile("index.html")` excluyendo `/api`, Serilog o logging a archivo `logs/` (rolling diario), registro de `CheckScheduler`, `AlertDispatcher`, `DailyMaintenanceService`, `TimeProvider.System`.
  - `ApiFactory : WebApplicationFactory<Program>` con `TestDatabase` y hosted services de chequeo deshabilitados.

- [ ] **Step 1: Tests fallidos**:
  - Sin cookie `GET /api/monitors` → 401; login con credenciales sembradas → 200 y luego 200; password mala → 401.
  - Crear cliente duplicado → 409; borrar cliente con monitores → 409.
  - Crear monitor con `url="ftp://x"` → 400; `intervalMinutes=0` → 400; `timeoutSeconds=90` → 400; válido → 201 y aparece en `GET /api/monitors` con `status="Pending"`.
  - **Pausar monitor Down** con incidente abierto → 200, estado `Paused`, incidente con `EndedAt`, dispatcher sin alertas.
  - Detalle con incidente de 1 h en las últimas 24 h y monitor creado hace 10 días → `uptime24h=95.83`.
  - `GET /health` sin auth → 200.
- [ ] **Step 2: Run** → FAIL. **Step 3: Implementar.** **Step 4: Run** `dotnet test` → PASS.
- [ ] **Step 5: Prueba manual**: `dotnet run --project src/MonitorApp.Api` con Postgres local y config de Telegram de prueba; crear monitor a `https://httpstat.us/500` (o similar) → alerta Telegram en ~1 min.
- [ ] **Step 6: Commit** `feat(api): endpoints, auth, hosting como Windows Service`

---

### Task 8: Panel Angular

**Files:**
- Create: `src/MonitorApp.Web/` (`ng new MonitorApp.Web --routing --style=scss --ssr=false`), `proxy.conf.json` (`/api` → `http://localhost:5080`)
- Create: `src/app/core/{auth.service.ts,auth.guard.ts,api.service.ts,models.ts,status.ts}`
- Create: `src/app/pages/{login,dashboard,monitor-detail,clients}/…`, `src/app/shared/monitor-form-dialog/…`
- Modify: `src/MonitorApp.Api/MonitorApp.Api.csproj` (no compilar `wwwroot` de Angular en dev; el build Angular sale a `src/MonitorApp.Api/wwwroot` vía `outputPath` en `angular.json`, `wwwroot/` en `.gitignore`)
- Test: `src/app/core/status.spec.ts`, `src/app/core/auth.service.spec.ts`

**Interfaces:**
- Consumes: endpoints de Task 7.
- Produces:
  - `status.ts`: `statusColor(s: MonitorStatus): 'up'|'down'|'paused'|'pending'`, `formatDuration(seconds: number): string` (mismo formato que Telegram: `45s`, `3m 20s`, `1h 05m`, `2d 4h`), `formatUptime(p: number): string` (`"99.95%"`).
  - `AuthService`: `login(email,pw)`, `logout()`, `me(): Observable<{email}|null>`, signal `user`. Interceptor: 401 → navegar a `/login`.
  - Rutas: `/login`; con guard: `/` dashboard, `/monitors/:id`, `/clients`.

- [ ] **Step 1: Tests fallidos** de `status.ts` (valores de arriba) y `AuthService.me()` devolviendo `null` en 401.
- [ ] **Step 2: Run** `npm test -- --watch=false` → FAIL. **Step 3: Implementar servicios.** **Step 4: Run** → PASS.
- [ ] **Step 5: Pantallas** (Angular Material):
  - Login.
  - Dashboard: contadores Up/Down/Pausados; tabla agrupada por cliente (punto de color, nombre, URL, uptime 24h, último ms, última verificación relativa); acciones pausar/reanudar/editar/eliminar; botón "Nuevo monitor" abre `monitor-form-dialog` (validaciones iguales a la API); polling 30 s.
  - Detalle: uptime 24h/7d/30d, gráfico de línea ng2-charts de tiempos de respuesta (selector 24h/7d/30d → `hours` 24/168/720, puntos fallidos en rojo), tabla de incidentes.
  - Clientes: tabla + crear/editar/eliminar (mostrar error del 409).
- [ ] **Step 6: Verificación manual**: `ng serve` + API corriendo; login, crear cliente y monitor, verlo pasar de Pending a Up.
- [ ] **Step 7: `ng build`** → salida en `src/MonitorApp.Api/wwwroot`; `dotnet run` sirve el panel en `http://localhost:5080`.
- [ ] **Step 8: Commit** `feat(web): panel Angular`

---

### Task 9: Despliegue (GitHub Actions + Windows Server)

**Files:**
- Create: `.github/workflows/deploy.yml`, `deploy/deploy.ps1`, `deploy/appsettings.Production.example.json`, `docs/deploy/windows-server.md`

**Interfaces:**
- Produces:
  - `deploy.ps1 -ZipPath <ruta> [-AppDir C:\apps\MonitorApp] [-ServiceName MonitorApp] [-HealthUrl http://localhost:5080/health]`: detener servicio → mover `AppDir` a `AppDir.bak` (borrando backup previo) → extraer zip a `AppDir` → copiar `appsettings.Production.json` y `logs\` desde el backup → iniciar servicio → hasta 60 s esperando 200 en `HealthUrl` → si falla: detener, restaurar backup, iniciar, `exit 1`.
  - Workflow `deploy.yml` (`push` a `main` + `workflow_dispatch`), `ubuntu-latest`:
    - service `postgres:16` → `MONITORAPP_TEST_DB`.
    - setup-node (versión mínima que pida Angular 22) + `npm ci` + `npm test -- --watch=false` + `ng build` en `src/MonitorApp.Web`.
    - setup-dotnet 10 + `dotnet test` + `dotnet publish src/MonitorApp.Api -c Release -r win-x64 --self-contained false -o out` + `zip`.
    - Llave SSH desde secret `DEPLOY_SSH_KEY` a `~/.ssh/id_ed25519`; `known_hosts` desde secret `DEPLOY_KNOWN_HOSTS`.
    - `scp` zip y `deploy.ps1` a `C:/apps/MonitorApp-deploy/` usando `DEPLOY_HOST`, `DEPLOY_USER`, `DEPLOY_PORT` (default 22).
    - `ssh … "powershell -NoProfile -ExecutionPolicy Bypass -File C:\apps\MonitorApp-deploy\deploy.ps1 -ZipPath C:\apps\MonitorApp-deploy\monitorapp.zip"`.
  - `windows-server.md` (pasos únicos): instalar ASP.NET Core Runtime 10 (Hosting Bundle); crear BD y usuario en el Postgres existente (SQL listo para copiar); crear `C:\apps\MonitorApp\appsettings.Production.json` desde el ejemplo (`ConnectionStrings:Default`, `Telegram:BotToken/ChatId`, `Admin:Email/Password`, `Monitoring:DisplayTimeZone`); `sc.exe create MonitorApp binPath= "C:\apps\MonitorApp\MonitorApp.Api.exe" start= delayed-auto` + recuperación `sc.exe failure MonitorApp reset= 86400 actions= restart/5000/restart/5000/restart/5000` + variable `ASPNETCORE_ENVIRONMENT=Production`; IIS: instalar URL Rewrite + ARR, habilitar proxy en ARR, sitio para el subdominio con binding HTTPS y certificado, `web.config` con regla rewrite a `http://localhost:5080/{R:1}` y `X-Forwarded-Proto`; OpenSSH Server habilitado, llave pública en `administrators_authorized_keys` con ACL correcta, puerto 22 abierto solo si hace falta; no abrir 5080 en el firewall; crear bot con @BotFather y obtener `chat_id` del grupo.

- [ ] **Step 1: Escribir `deploy.ps1`** y probar local en Windows contra un zip de `dotnet publish` y un servicio de prueba: caso OK (health 200) y caso fallido (zip con `appsettings` que rompe el arranque) → restaura backup y sale con 1.
- [ ] **Step 2: Escribir workflow** y validar sintaxis con `actionlint` (si está disponible) o push a una rama y revisar que el job de build/test pase (deploy solo en `main`).
- [ ] **Step 3: Escribir `windows-server.md`** y `appsettings.Production.example.json` (sin secretos reales).
- [ ] **Step 4: Commit** `ci: build, test y despliegue por SSH a Windows Server`
- [ ] **Step 5 (con el usuario):** ejecutar los pasos de `windows-server.md` en el VPS, cargar secrets en GitHub, push a `main`, verificar `https://<subdominio>/health` y una alerta real de Telegram.

---

### Task 10: CLAUDE.md y README

**Files:**
- Create: `CLAUDE.md`; Modify: `README.md`

- [ ] **Step 1:** `CLAUDE.md` con encabezado estándar: comandos (`dotnet test`, test único `dotnet test --filter "FullyQualifiedName~MonitorEvaluatorTests"`, `MONITORAPP_TEST_DB`, `dotnet run --project src/MonitorApp.Api`, `npm start`/`npm test` en `src/MonitorApp.Web`, migraciones EF); arquitectura (proceso único, flujo Scheduler→Processor→Evaluator→Dispatcher, confirmación de 2 fallos, Windows Service tras IIS, despliegue); enlaces a spec y `docs/deploy/windows-server.md`.
- [ ] **Step 2:** `README.md`: qué es, cómo correr en local, backlog (copiado de No-objetivos del spec).
- [ ] **Step 3: Commit** `docs: CLAUDE.md y README`
