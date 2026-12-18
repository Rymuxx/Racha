#requires -Version 7.2
<#
.SYNOPSIS
Genera el portable, el MSI, las fuentes y sus sumas SHA-256 sin publicar ni instalar nada.
.DESCRIPTION
Ejecutar desde un clon de Racha en Windows x64, con Git y el SDK de .NET 10.0.405 x64.
Compila únicamente el contenido de HEAD. Los cambios locales sin confirmar no se incluyen.
Usa el paquete de OBS 32.2.2 verificado y el runtime de escritorio del SDK local.
.EXAMPLE
./Publicar.ps1 -Version 2.1.0 -Dotnet C:\sdk\dotnet.exe -ObsZip C:\deps\OBS-Racha-32.2.2.zip -Salida C:\artifacts
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,4})$')]
    [string]$Version,
    [string]$Dotnet = 'dotnet.exe',
    [string]$ObsZip = (Join-Path $PSScriptRoot 'OBS-Racha-32.2.2.zip'),
    [string]$Salida = (Join-Path $PSScriptRoot 'dist\release')
)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Usa pwsh x64 en Windows.' }
$v = [Version]$Version
if ($v.Major -gt 255 -or $v.Minor -gt 255 -or $v.Build -gt 65534) {
    throw 'La versión debe estar entre 0.0.0 y 255.255.65534 para el MSI y los ensamblados.'
}
$obsSha = '6D73ECA69694B18917A69B43D02F2FC9C46B3237AD8B2293EF3E20BDFBC12EA9'
$ObsZip = (Resolve-Path -LiteralPath $ObsZip).ProviderPath
if ((Get-FileHash -LiteralPath $ObsZip -Algorithm SHA256).Hash -cne $obsSha) {
    throw 'El SHA-256 de OBS-Racha-32.2.2.zip no coincide. No se ha extraído nada.'
}
$Dotnet = if (Test-Path -LiteralPath $Dotnet -PathType Leaf) {
    (Resolve-Path -LiteralPath $Dotnet).ProviderPath
} else { (Get-Command -Name $Dotnet -CommandType Application | Select-Object -First 1).Source }
$sdk = Split-Path -Parent $Dotnet
$csc = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (![IO.File]::Exists($csc)) { throw 'No está disponible el compilador de .NET Framework x64 de Windows.' }
$git = (Get-Command git.exe -CommandType Application | Select-Object -First 1).Source
$gitRoot = & $git -C $PSScriptRoot rev-parse --show-toplevel
if ($LASTEXITCODE -ne 0 -or [IO.Path]::GetFullPath($gitRoot) -ne $PSScriptRoot) {
    throw 'Publicar.ps1 debe estar en la raíz del repositorio Git de Racha.'
}
$Salida = [IO.Path]::TrimEndingDirectorySeparator($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Salida))
$assets = 'Racha-Portable.exe','Racha-Setup.msi','Racha-codigo.zip','SHA256SUMS.txt'
foreach ($asset in $assets) {
    if (Test-Path -LiteralPath (Join-Path $Salida $asset)) { throw "Ya existe $asset en el destino. Usa otra carpeta de salida." }
}

function VerificarHostRacha([string]$Archivo, [string]$Relativa) {
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($Archivo)
    if ($info.FileVersion -ne "$Version.0") { throw "Versión inesperada en $Archivo." }
    # El campo AppRelative de los apphost de .NET 10 lleva el indicador 2,
    # un byte reservado y la ruta UTF-8 terminada en cero.
    $binario = [Text.Encoding]::Latin1.GetString([IO.File]::ReadAllBytes($Archivo))
    if (!$binario.Contains(([string][char]2 + [char]0 + $Relativa + [char]0))) {
        throw "$Archivo no apunta al runtime privado $Relativa."
    }
    $fxr = Join-Path (Split-Path -Parent $Archivo) "$Relativa\host\fxr"
    if (!(Test-Path -LiteralPath $fxr -PathType Container)) { throw "No se encuentra $fxr." }
}

function ComprimirRacha([string]$Carpeta, [string]$Archivo) {
    $zip = [IO.Compression.ZipFile]::Open($Archivo, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $fecha = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
        [string[]]$paths = [IO.Directory]::GetFiles($Carpeta, '*', [IO.SearchOption]::AllDirectories)
        [Array]::Sort($paths, [StringComparer]::Ordinal)
        foreach ($path in $paths) {
            $rel = [IO.Path]::GetRelativePath($Carpeta,$path).Replace('\','/')
            $level = if ($path -match '\.(zip|gz)$') { [IO.Compression.CompressionLevel]::NoCompression }
                     else { [IO.Compression.CompressionLevel]::Optimal }
            $entry = $zip.CreateEntry($rel, $level)
            $entry.LastWriteTime = $fecha
            $source = [IO.File]::OpenRead($path)
            try {
                $stream = $entry.Open()
                try { $source.CopyTo($stream) } finally { $stream.Dispose() }
            } finally { $source.Dispose() }
        }
    } finally { $zip.Dispose() }
}

# Trabajar en una carpeta nueva. No reutilizar resultados de dist ni archivos
# locales ajenos a la revisión que también se entregará como código fuente.
$null = [IO.Directory]::CreateDirectory($Salida)
$tmp = Join-Path $Salida ('.racha-' + [Guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($tmp)
try {
    $src = Join-Path $tmp 'src'
    $stage = Join-Path $tmp 'stage'
    $codigo = Join-Path $tmp 'Racha-codigo.zip'
    $paquete = Join-Path $tmp 'Racha.zip'
    $portable = Join-Path $tmp 'Racha-Portable.exe'
    $msi = Join-Path $tmp 'Racha-Setup.msi'

    & $git -C $PSScriptRoot archive --format=zip "--output=$codigo" HEAD
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo exportar HEAD con git archive.' }
    [IO.Compression.ZipFile]::ExtractToDirectory($codigo, $src)
    foreach ($rel in 'Compilar.ps1','PrepararRuntime.ps1','Publicar.ps1','instalador\Lanzador.cs','instalador\CrearMsi.ps1','Guia.md','ui\Fonts\LICENSE.txt') {
        if (![IO.File]::Exists((Join-Path $src $rel))) { throw "Falta $rel en HEAD. Confirma los archivos antes de empaquetar." }
    }
    $licencia = 'LICENSE','LICENSE.txt','LICENCIA.txt','LICENSE.md' | Where-Object { [IO.File]::Exists((Join-Path $src $_)) } | Select-Object -First 1
    if (!$licencia) { throw 'Falta la licencia de Racha en HEAD.' }
    Write-Host "Preparando Racha $Version para Windows x64…"
    & "$src\Compilar.ps1" -Portable -Version $Version -Dotnet $Dotnet
    [IO.Compression.ZipFile]::ExtractToDirectory($ObsZip, $stage)
    $null = & "$src\PrepararRuntime.ps1" -Sdk $sdk -Destino $stage
    [IO.File]::Copy("$src\dist\Racha\Racha.exe", "$stage\Racha.exe")
    [IO.File]::Copy("$src\dist\motor\Racha.Capture.exe", "$stage\componentes\Racha.Capture.exe")
    [IO.File]::Copy("$src\dist\media\Racha.Media.exe", "$stage\componentes\Racha.Media.exe")
    [IO.File]::Copy("$src\$licencia", "$stage\$licencia")
    [IO.File]::Copy("$src\Guia.md", "$stage\Guia.md")
    [IO.File]::Copy("$src\ui\Fonts\LICENSE.txt", "$stage\Inter-LICENSE.txt")
    [IO.File]::Copy($codigo, "$stage\Racha-codigo.zip")
    VerificarHostRacha "$stage\Racha.exe" 'componentes\runtime'
    VerificarHostRacha "$stage\componentes\Racha.Capture.exe" 'runtime'
    VerificarHostRacha "$stage\componentes\Racha.Media.exe" 'runtime'

    Write-Host 'Comprimiendo el paquete integrado…'
    ComprimirRacha $stage $paquete
    $sha = (Get-FileHash -LiteralPath $paquete -Algorithm SHA256).Hash
    $atributos = @"
using System.Reflection;
[assembly: AssemblyTitle("Racha")]
[assembly: AssemblyCompany("Racha")]
[assembly: AssemblyProduct("Racha")]
[assembly: AssemblyVersion("$Version.0")]
[assembly: AssemblyFileVersion("$Version.0")]
[assembly: AssemblyInformationalVersion("$Version")]
internal static class Package { internal const string Hash = "$sha"; }
"@
    [IO.File]::WriteAllText("$tmp\Version.cs", $atributos, [Text.Encoding]::UTF8)
    Push-Location -LiteralPath $tmp
    try {
        $argsCsc = @(
            '/nologo','/noconfig','/target:winexe','/platform:x64','/optimize+','/codepage:65001',
            '/reference:System.dll','/reference:System.Core.dll','/reference:System.Drawing.dll',
            '/reference:System.IO.Compression.dll','/reference:System.Windows.Forms.dll',
            '/win32icon:src\ui\racha.ico','/win32manifest:src\ui\app.manifest',
            '/resource:Racha.zip,Racha.zip','/out:Racha-Portable.exe','src\instalador\Lanzador.cs','Version.cs'
        )
        & $csc @argsCsc
        if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar el lanzador de Racha.' }
    } finally { Pop-Location }
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($portable)
    if ($info.ProductName -cne 'Racha' -or $info.FileVersion -cne "$Version.0") {
        throw 'El nombre o la versión del portable no son compatibles con el actualizador.'
    }

    Write-Host 'Creando el instalador MSI…'
    $null = & "$src\instalador\CrearMsi.ps1" -Exe $portable -Version $Version -Salida $msi
    $sumas = foreach ($asset in $assets[0..2]) {
        $hash = (Get-FileHash -LiteralPath (Join-Path $tmp $asset) -Algorithm SHA256).Hash
        $hash.ToLowerInvariant() + '  ' + $asset
    }
    [IO.File]::WriteAllText("$tmp\SHA256SUMS.txt", ($sumas -join [char]10) + [char]10, [Text.Encoding]::ASCII)
    foreach ($asset in $assets) {
        $final = Join-Path $Salida $asset
        [IO.File]::Move((Join-Path $tmp $asset), $final)
        Write-Output $final
    }
} finally {
    $check = [IO.Path]::GetFullPath($tmp)
    if ([IO.Path]::GetDirectoryName($check) -eq $Salida -and [IO.Path]::GetFileName($check) -match '^\.racha-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $check -Recurse -Force
    }
}
