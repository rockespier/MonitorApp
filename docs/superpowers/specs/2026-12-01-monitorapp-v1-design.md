# MonitorApp v1 — Diseño

## Intención
Herramienta interna para monitorear los websites de los clientes y enterarse de una caída antes que el cliente, para resolver más rápido. Inspirada en la función "website monitoring" de UptimeRobot (funcionalidad, no marca ni diseño).

## Objetivos (v1)
- Registrar **Clientes** y sus **Monitores** (URL a chequear).
- Chequear cada monitor periódicamente (HTTP/HTTPS) y guardar resultado y tiempo de respuesta.
- Detectar caída/recuperación y alertar por **Telegram** (caída y recuperación con duración).
- Panel Angular: estado actual de todos los monitores, detalle con historial, uptime % (24h / 7d / 30d) y gráfico de tiempo de respuesta, lista de incidentes.
- Un solo usuario (admin) con login.

## No-objetivos (v1) → Backlog
- Usuarios de equipo (varios logins, roles).
- Acceso de clientes a sus reportes.
- Página pública de estado por cliente.
- Alertas por WhatsApp (requiere WhatsApp Business API: verificación, plantillas, costo por mensaje).
- Reportes periódicos (email/PDF mensual de uptime).
- Chequeo por palabra clave, vencimiento de certificado SSL, ping/puerto.
- Chequeo desde múltiples ubicaciones.
- Monitoreo externo del propio VPS (heartbeat hacia un servicio externo): si el VPS cae, v1 no avisa.

## Anti-objetivos
- Falsas alarmas: una alerta que no corresponde a una caída real le quita confianza a la herramienta. Por eso se confirma antes de alertar.
- Copiar nombre, logo o look de UptimeRobot.

## Restricciones
- Backend .NET 10 (ASP.NET Core), frontend Angular (última estable), PostgreSQL.
- VPS **Windows Server 2022**, sin Docker.
- Despliegue con **GitHub Actions**: compilar, empaquetar y copiar por **SSH/SCP** al VPS.

## Enfoques considerados
1. **Un solo servicio .NET (API + chequeos en segundo plano)** — **elegido**. Lo más simple de desplegar y mantener para un usuario. El motor de chequeo vive en su propio proyecto para poder separarlo después.
2. API y Worker como procesos separados — más robusto/escalable, pero duplica piezas desde el día 1.
3. Hangfire/Quartz para programar chequeos — dependencia pesada para algo que resuelve un `BackgroundService` con temporizador.

## Diseño

### Estructura de la solución
- `src/MonitorApp.Api` — ASP.NET Core: API REST, auth, sirve el build de Angular (`wwwroot`), hospeda el `BackgroundService` de chequeos.
- `src/MonitorApp.Core` — entidades, lógica de estado/incidentes, interfaces (notificador, repositorios).
- `src/MonitorApp.Infrastructure` — EF Core (Npgsql), cliente HTTP de chequeo, notificador Telegram.
- `src/MonitorApp.Web` — Angular.
- `tests/` — xUnit para Core/Infrastructure.

### Modelo de datos
- **Cliente**: nombre, contacto, notas.
- **Monitor**: cliente, nombre, URL, intervalo (min 1 min, default 5), timeout (default 30s), activo/pausado, estado actual (Up/Down/Pending/Paused), última verificación.
- **Chequeo**: monitor, fecha, éxito, código HTTP, tiempo de respuesta ms, error.
- **Incidente**: monitor, inicio, fin, duración, causa (código/error).
- **ResumenDiario**: monitor, fecha, % uptime, tiempo de respuesta promedio (para reportes rápidos y futuro acceso de clientes).

Retención: chequeos crudos 90 días (limpieza diaria); resúmenes diarios indefinidos.

### Motor de chequeo
- `BackgroundService` que cada ~10s selecciona monitores activos con próxima ejecución vencida y los chequea en paralelo (límite de concurrencia configurable, p.ej. 20).
- `HttpClient` vía `IHttpClientFactory`: GET, sigue redirecciones, timeout del monitor. **Up** = respuesta 2xx/3xx dentro del timeout; cualquier otra cosa = fallo.
- **Confirmación**: un fallo dispara un reintento a los 30s; solo con 2 fallos consecutivos el monitor pasa a **Down**, se abre Incidente y se alerta. El primer éxito tras Down cierra el Incidente y alerta recuperación con duración.

### Alertas Telegram
- Bot de Telegram (token) + `chat_id` en configuración. Puede ser un grupo: así el equipo recibe alertas sin esperar a la funcionalidad de usuarios.
- Mensajes: 🔴 caída (cliente, monitor, URL, causa, hora) y 🟢 recuperación (duración).
- Interfaz `INotifier` para agregar WhatsApp/email después.
- Si Telegram falla, se registra en log y se reintenta; no bloquea los chequeos.

### Auth
- ASP.NET Core Identity con cookie; usuario admin sembrado desde configuración en el primer arranque. Identity deja listo el camino a usuarios de equipo y de clientes.

### Panel Angular
- Login.
- Dashboard: lista de monitores agrupada por cliente con estado (verde/rojo/gris), uptime 24h y último tiempo de respuesta; contadores arriba (Up/Down/Pausados).
- Detalle de monitor: uptime 24h/7d/30d, gráfico de tiempo de respuesta, lista de incidentes.
- CRUD de clientes y monitores; pausar/reanudar.
- Refresco automático cada 30s (polling; SignalR queda para después).

### Hosting en Windows Server 2022
- La app corre como **Windows Service** (`UseWindowsService`) con Kestrel. Se evita IIS como host porque el reciclado/idle del app pool detiene el `BackgroundService`.
- HTTPS: el VPS ya usa IIS y hay subdominio disponible. Kestrel escucha solo en `http://localhost:<puerto>`; un sitio IIS para el subdominio hace de **proxy inverso** (URL Rewrite + ARR) con el certificado TLS del subdominio. La app usa `ForwardedHeaders`.
- PostgreSQL ya instalado en el VPS: se crea una base y un usuario dedicados para MonitorApp.
- Migraciones EF Core aplicadas al arrancar (una sola instancia).
- Secretos (cadena de conexión, token Telegram, admin inicial) en `appsettings.Production.json` en el servidor, fuera del repo; el despliegue no lo sobrescribe.

### Despliegue (GitHub Actions)
- Disparador: push a `main` (y manual).
- Job: `ng build` → copiar a `wwwroot` → `dotnet test` → `dotnet publish -c Release -r win-x64 --self-contained false` → zip.
- `scp` del zip al VPS (OpenSSH Server de Windows) y `ssh` ejecuta un script PowerShell: detener servicio → respaldar carpeta actual → extraer → conservar `appsettings.Production.json` → iniciar servicio → verificar `/health`; si falla, restaurar respaldo.
- Secretos de GitHub: host, usuario, llave SSH privada.

## Decisiones propias (revisar)
- Confirmación con 2 fallos + reintento a 30s.
- Up = 2xx/3xx.
- Retención 90 días de chequeos crudos.
- Windows Service en vez de IIS.
- Migraciones al arranque.
- Polling cada 30s en el panel.

## Queda al criterio del implementador
- Librería de gráficos y UI de Angular.
- Detalles de estilos y layout del panel.
- Nombres exactos de endpoints.
