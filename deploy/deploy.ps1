# Despliega MonitorApp en el VPS (Windows PowerShell 5.1+). Lo ejecuta GitHub Actions por SSH.
#   1. detiene el servicio   2. respalda el contenido de la carpeta   3. reemplaza el contenido con el zip
#   4. conserva appsettings.Production.json y logs   5. inicia el servicio
#   6. espera /health = 200; si falla, restaura el respaldo y sale con 1
# La carpeta en si NO se mueve ni se recrea: es la carpeta fisica del sitio IIS y conserva sus permisos.
# Nota: archivo en ASCII a proposito (PowerShell 5.1 lee UTF-8 sin BOM como ANSI).
param(
    [Parameter(Mandatory = $true)][string]$ZipPath,
    [string]$AppDir = 'D:\IISSites\monitor.rtres.net',
    [string]$ServiceName = 'MonitorApp',
    [string]$HealthUrl = 'http://localhost:5080/health',
    [int]$HealthTimeoutSeconds = 60
)

$ErrorActionPreference = 'Stop'
$backupDir = "$AppDir.bak"
$preserve = @('appsettings.Production.json', 'logs')

function Write-Step([string]$msg) { Write-Host "[deploy] $msg" }

function Stop-App {
    $svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
    if ($svc -and $svc.Status -ne 'Stopped') {
        Write-Step "Deteniendo servicio $ServiceName"
        Stop-Service -Name $ServiceName -Force
        Start-Sleep -Seconds 2 # liberar archivos bloqueados
    }
}

function Start-App {
    Write-Step "Iniciando servicio $ServiceName"
    Start-Service -Name $ServiceName
}

function Wait-Healthy {
    $deadline = (Get-Date).AddSeconds($HealthTimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $res = Invoke-WebRequest -Uri $HealthUrl -UseBasicParsing -TimeoutSec 5
            if ($res.StatusCode -eq 200) { return $true }
        }
        catch { }
        Start-Sleep -Seconds 1
    }
    return $false
}

function Clear-Dir([string]$dir) {
    Get-ChildItem -LiteralPath $dir -Force | Remove-Item -Recurse -Force
}

function Copy-Contents([string]$from, [string]$to) {
    Get-ChildItem -LiteralPath $from -Force | Copy-Item -Destination $to -Recurse -Force
}

function Copy-Preserved([string]$from, [string]$to) {
    foreach ($item in $preserve) {
        $src = Join-Path $from $item
        if (Test-Path $src) { Copy-Item $src (Join-Path $to $item) -Recurse -Force }
    }
}

if (-not (Test-Path $ZipPath)) { throw "No existe el paquete $ZipPath" }

Stop-App

if (-not (Test-Path $AppDir)) { New-Item -ItemType Directory -Force $AppDir | Out-Null }
if (Test-Path $backupDir) { Remove-Item $backupDir -Recurse -Force }
Write-Step "Respaldando contenido de $AppDir -> $backupDir"
New-Item -ItemType Directory -Force $backupDir | Out-Null
Copy-Contents $AppDir $backupDir

try {
    Write-Step "Extrayendo $ZipPath"
    Clear-Dir $AppDir
    Expand-Archive -Path $ZipPath -DestinationPath $AppDir -Force
    Copy-Preserved $backupDir $AppDir

    Start-App
    if (-not (Wait-Healthy)) { throw "la nueva version no respondio en $HealthTimeoutSeconds s" }
    Write-Step "OK: $HealthUrl responde 200"
    exit 0
}
catch {
    Write-Step "ERROR: $($_.Exception.Message). Restaurando respaldo."
    try { Stop-App } catch { Write-Step "No se pudo detener el servicio: $($_.Exception.Message)" }
    Clear-Dir $AppDir
    Copy-Contents $backupDir $AppDir
    Start-App
    exit 1
}
