# Prueba local de deploy.ps1 sin servicio real: reemplaza los cmdlets de servicio y de health check.
# Uso: powershell -NoProfile -ExecutionPolicy Bypass -File deploy/test-deploy.ps1
$ErrorActionPreference = 'Stop'
$deploy = Join-Path $PSScriptRoot 'deploy.ps1'
$root = Join-Path ([IO.Path]::GetTempPath()) ("deploytest_" + [guid]::NewGuid().ToString('N'))
$failures = 0

function New-TestZip([string]$version) {
    $src = Join-Path $root "pkg_$version"
    New-Item -ItemType Directory -Force $src | Out-Null
    Set-Content (Join-Path $src 'version.txt') $version
    Set-Content (Join-Path $src 'appsettings.json') '{}'
    Set-Content (Join-Path $src "$version.txt") $version # archivo propio de cada version
    $zip = Join-Path $root "pkg_$version.zip"
    Compress-Archive -Path (Join-Path $src '*') -DestinationPath $zip -Force
    return $zip
}

function Invoke-Deploy([string]$zip, [string]$appDir, [bool]$healthy, [string]$failStartForVersion = '') {
    $stubs = @"
function global:Get-Service { param([string]`$Name) [pscustomobject]@{ Name = `$Name; Status = 'Running' } }
function global:Stop-Service { param([string]`$Name, [switch]`$Force) }
function global:Start-Service { param([string]`$Name)
  `$v = Get-Content (Join-Path '$appDir' 'version.txt') -ErrorAction SilentlyContinue
  if ('$failStartForVersion' -and `$v -eq '$failStartForVersion') { throw 'El servicio no pudo iniciarse' } }
function global:Invoke-WebRequest { param(`$Uri, [switch]`$UseBasicParsing, `$TimeoutSec)
  if (`$$($healthy.ToString().ToLower())) { [pscustomobject]@{ StatusCode = 200 } } else { throw 'down' } }
"@
    $stubFile = Join-Path $root 'stubs.ps1'
    Set-Content $stubFile $stubs
    & powershell -NoProfile -ExecutionPolicy Bypass -Command ". '$stubFile'; & '$deploy' -ZipPath '$zip' -AppDir '$appDir' -HealthTimeoutSeconds 3; exit `$LASTEXITCODE" | Out-Null
    return $LASTEXITCODE
}

function Assert([bool]$cond, [string]$msg) {
    if ($cond) { Write-Host "ok   - $msg" } else { Write-Host "FAIL - $msg" -ForegroundColor Red; $script:failures++ }
}

try {
    New-Item -ItemType Directory -Force $root | Out-Null
    $appDir = Join-Path $root 'MonitorApp'
    New-Item -ItemType Directory -Force (Join-Path $appDir 'logs') | Out-Null
    Set-Content (Join-Path $appDir 'version.txt') 'v1'
    Set-Content (Join-Path $appDir 'appsettings.Production.json') '{"secret":1}'
    Set-Content (Join-Path $appDir 'logs\old.log') 'log'
    # Permiso explicito en la carpeta (como el del servicio): se pierde si la carpeta se mueve/recrea
    $acl = Get-Acl $appDir
    $acl.AddAccessRule((New-Object Security.AccessControl.FileSystemAccessRule('Everyone', 'ReadData', 'Allow')))
    Set-Acl $appDir $acl
    $hasAce = { @((Get-Acl $appDir).Access | Where-Object { -not $_.IsInherited -and $_.IdentityReference -match 'Everyone' }).Count -gt 0 }

    # Caso 1: despliegue sano
    $code = Invoke-Deploy (New-TestZip 'v2') $appDir $true
    Assert ($code -eq 0) 'despliegue sano sale con 0'
    Assert (& $hasAce) 'la carpeta del sitio se conserva (permisos intactos)'
    Assert ((Get-Content (Join-Path $appDir 'version.txt')) -eq 'v2') 'se instala la versión nueva'
    Assert ((Get-Content (Join-Path $appDir 'appsettings.Production.json')) -eq '{"secret":1}') 'conserva appsettings.Production.json'
    Assert (Test-Path (Join-Path $appDir 'logs\old.log')) 'conserva logs'

    # Caso 2: la nueva versión no responde /health → rollback
    $code = Invoke-Deploy (New-TestZip 'v3') $appDir $false
    Assert ($code -eq 1) 'health fallido sale con 1'
    Assert ((Get-Content (Join-Path $appDir 'version.txt')) -eq 'v2') 'restaura la versión anterior'
    Assert ((Get-Content (Join-Path $appDir 'appsettings.Production.json')) -eq '{"secret":1}') 'appsettings intacto tras rollback'
    Assert (& $hasAce) 'permisos intactos tras rollback'
    Assert (-not (Test-Path (Join-Path $appDir 'v3.txt'))) 'rollback no deja archivos de la version fallida'

    # Caso 3: la nueva version no logra iniciar el servicio (p. ej. migracion rota) -> rollback
    $code = Invoke-Deploy (New-TestZip 'v4') $appDir $true 'v4'
    Assert ($code -eq 1) 'servicio que no inicia sale con 1'
    Assert ((Get-Content (Join-Path $appDir 'version.txt')) -eq 'v2') 'restaura tras fallo de inicio'

    # Caso 4: zip corrupto -> rollback
    $bad = Join-Path $root 'corrupto.zip'
    Set-Content $bad 'esto no es un zip'
    $code = Invoke-Deploy $bad $appDir $true
    Assert ($code -eq 1) 'zip corrupto sale con 1'
    Assert ((Get-Content (Join-Path $appDir 'version.txt')) -eq 'v2') 'restaura tras zip corrupto'
    Assert (Test-Path (Join-Path $appDir 'appsettings.Production.json')) 'appsettings presente tras zip corrupto'
}
finally {
    Remove-Item -Recurse -Force $root -ErrorAction SilentlyContinue
}

if ($failures -gt 0) { Write-Host "$failures fallo(s)"; exit 1 }
Write-Host 'Todas las pruebas pasaron'
