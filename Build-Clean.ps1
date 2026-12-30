$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Find-GameDirectory {
    $candidates = @(
        'C:\Program Files (x86)\Steam\steamapps\common\Cell to Singularity',
        'C:\Program Files\Steam\steamapps\common\Cell to Singularity'
    )

    foreach ($candidate in $candidates) {
        if (Test-Path (Join-Path $candidate 'CellToSingularity.exe')) {
            return $candidate
        }
    }

    $steamPaths = @()
    foreach ($key in @(
        'HKCU:\Software\Valve\Steam',
        'HKLM:\Software\WOW6432Node\Valve\Steam'
    )) {
        try {
            $value = (Get-ItemProperty -Path $key -ErrorAction Stop).SteamPath
            if ($value) { $steamPaths += $value }
        } catch {}
    }

    foreach ($steam in ($steamPaths | Select-Object -Unique)) {
        $libraryFile = Join-Path $steam 'steamapps\libraryfolders.vdf'
        $libraries = @($steam)

        if (Test-Path $libraryFile) {
            $raw = Get-Content $libraryFile -Raw
            foreach ($match in [regex]::Matches($raw, '"path"\s+"([^"]+)"')) {
                $libraries += $match.Groups[1].Value.Replace('\\', '\')
            }
        }

        foreach ($library in ($libraries | Select-Object -Unique)) {
            $candidate = Join-Path $library 'steamapps\common\Cell to Singularity'
            if (Test-Path (Join-Path $candidate 'CellToSingularity.exe')) {
                return $candidate
            }
        }
    }

    return $null
}

Write-Host ''
Write-Host '========================================' -ForegroundColor Cyan
Write-Host '          CELLSMOD BUILD CLEAN' -ForegroundColor Cyan
Write-Host '========================================' -ForegroundColor Cyan

$game = Find-GameDirectory
if (!$game) {
    throw 'No se encontro Cell to Singularity. Instala el juego desde Steam antes de compilar.'
}
Write-Host "Juego detectado: $game" -ForegroundColor Green

$old = @(
    (Join-Path $root 'Launcher\bin'),
    (Join-Path $root 'Launcher\obj'),
    (Join-Path $root 'GameMod\bin'),
    (Join-Path $root 'GameMod\obj'),
    (Join-Path $root 'NativeBootstrap\x64'),
    (Join-Path $root 'NativeBootstrap\.vs'),
    (Join-Path $root 'NativeBootstrap\NativeBootstrap'),
    (Join-Path $root 'dist')
)

foreach ($path in $old) {
    if (Test-Path $path) {
        Write-Host "Limpiando $path"
        Remove-Item $path -Recurse -Force
    }
}

Write-Host '[1/3] Compilando GameMod...' -ForegroundColor Yellow
dotnet build (Join-Path $root 'GameMod\CellToSingularityMod.csproj') -c Release "-p:GameDir=$game" -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) {
    throw 'Fallo la compilacion de GameMod.'
}

Write-Host '[2/3] Compilando NativeBootstrap x64...' -ForegroundColor Yellow
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path $vswhere)) {
    throw 'No se encontro vswhere.exe. Instala Visual Studio con Desarrollo de escritorio con C++.'
}

$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
if (!$msbuild -or !(Test-Path $msbuild)) {
    throw 'No se encontro MSBuild.'
}

& $msbuild (Join-Path $root 'NativeBootstrap\NativeBootstrap.vcxproj') /t:Rebuild /p:Configuration=Release /p:Platform=x64 /m
if ($LASTEXITCODE -ne 0) {
    throw 'Fallo la compilacion de NativeBootstrap. Revisa que el componente C++ y el Windows SDK esten instalados.'
}

Write-Host '[3/3] Publicando CellsMod.exe...' -ForegroundColor Yellow
$dist = Join-Path $root 'dist'
dotnet publish (Join-Path $root 'Launcher\CellToSingularityLauncher.csproj') -c Release -r win-x64 --self-contained true -o $dist -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) {
    throw 'Fallo la publicacion del launcher.'
}

$nativeDll = Join-Path $root 'NativeBootstrap\x64\Release\NativeBootstrap.dll'
$gameModDll = Join-Path $root 'GameMod\bin\Release\netstandard2.1\CellToSingularityMod.dll'

if (!(Test-Path $nativeDll)) {
    throw "No se encontro NativeBootstrap.dll en la ruta esperada: $nativeDll"
}
if (!(Test-Path $gameModDll)) {
    throw "No se encontro CellToSingularityMod.dll en la ruta esperada: $gameModDll"
}

Copy-Item -LiteralPath $nativeDll -Destination (Join-Path $dist 'NativeBootstrap.dll') -Force
Copy-Item -LiteralPath $gameModDll -Destination (Join-Path $dist 'CellToSingularityMod.dll') -Force

$required = @('CellsMod.exe', 'NativeBootstrap.dll', 'CellToSingularityMod.dll')
foreach ($name in $required) {
    $file = Join-Path $dist $name
    if (!(Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "Falta el archivo requerido: $name"
    }
}

Get-ChildItem -LiteralPath $dist -File |
    Where-Object { $_.Name -notin $required } |
    Remove-Item -Force

Write-Host ''
Write-Host 'COMPILACION COMPLETADA' -ForegroundColor Green
Write-Host "Salida: $dist" -ForegroundColor Green
Write-Host 'Archivos: CellsMod.exe, NativeBootstrap.dll, CellToSingularityMod.dll'
Write-Host 'Pulsa una tecla para cerrar esta ventana.'

try {
    [void][Console]::ReadKey($true)
} catch {}
