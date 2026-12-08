# Збирає Edge Light, публікує self-contained exe і пакує його в інсталятор.
# Використання: powershell.exe -NoProfile -ExecutionPolicy Bypass -File installer/build.ps1
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/EdgeLight.App/EdgeLight.App.csproj'
$iscc = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'
if (-not (Test-Path $iscc)) { $iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' }
if (-not (Test-Path $iscc)) {
    throw 'Inno Setup 6 не знайдено. Встановіть його з https://jrsoftware.org/isdl.php'
}

Get-Process EdgeLight -ErrorAction SilentlyContinue | Stop-Process -Force

dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -o (Join-Path $root 'dist/EdgeLight')
if ($LASTEXITCODE -ne 0) { throw 'publish failed' }

& $iscc (Join-Path $root 'installer/EdgeLight.iss')
if ($LASTEXITCODE -ne 0) { throw 'ISCC failed' }

Get-ChildItem (Join-Path $root 'dist') -Filter 'EdgeLight-*-setup.exe' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1 FullName, Length
