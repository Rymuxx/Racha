# Prepara .NET Desktop x64 privado para Racha. No registra ni instala nada en Windows.
# Con -Sdk se usa una copia local de confianza y no se realizan solicitudes de red.
[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][ValidateNotNullOrEmpty()][string]$Destino,
    [string]$Sdk
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$version = '10.0.16'

function RutaCompletaRacha([string]$Ruta) {
    if ($Ruta -notmatch '^(?:[A-Za-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+[\\/])') {
        throw "Se requiere una ruta absoluta. Se obtuvo '$Ruta'."
    }
    return [IO.Path]::GetFullPath($Ruta)
}
function ComprobarRuntimeRacha([string]$Raiz) {
    $necesarios = @(
        'dotnet.exe', 'LICENSE.txt', 'ThirdPartyNotices.txt',
        "host\fxr\$version\hostfxr.dll",
        "shared\Microsoft.NETCore.App\$version\coreclr.dll",
        "shared\Microsoft.NETCore.App\$version\hostpolicy.dll",
        "shared\Microsoft.NETCore.App\$version\Microsoft.NETCore.App.deps.json",
        "shared\Microsoft.WindowsDesktop.App\$version\PresentationFramework.dll",
        "shared\Microsoft.WindowsDesktop.App\$version\System.Windows.Forms.dll",
        "shared\Microsoft.WindowsDesktop.App\$version\Microsoft.WindowsDesktop.App.deps.json"
    )
    foreach ($rel in $necesarios) {
        $path = Join-Path $Raiz $rel
        if (![IO.File]::Exists($path)) { throw "No se encuentra el componente de .NET Desktop $version en '$path'." }
    }
    # Cabecera PE del host. Comprobar x64 sin ejecutar archivos del SDK ni del destino.
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $Raiz "host\fxr\$version\hostfxr.dll")))
    try {
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
            throw 'Se requiere el runtime de Windows x64.'
        }
    } finally { $reader.Dispose() }
}

$Destino = RutaCompletaRacha $Destino
$componentes = Join-Path $Destino 'componentes'
$runtime = Join-Path $componentes 'runtime'
if (Test-Path -LiteralPath $runtime) { throw "El destino '$runtime' ya existe. Usa una carpeta nueva." }
if ($Sdk) {
    $Sdk = RutaCompletaRacha $Sdk
    ComprobarRuntimeRacha $Sdk
    $null = [IO.Directory]::CreateDirectory($runtime)
    foreach ($rel in 'LICENSE.txt','ThirdPartyNotices.txt','dotnet.exe') {
        [IO.File]::Copy((Join-Path $Sdk $rel), (Join-Path $runtime $rel))
    }
    # No copiar SDK, packs, plantillas, ASP.NET ni otras versiones de .NET.
    foreach ($rel in 'host\fxr', 'shared\Microsoft.NETCore.App', 'shared\Microsoft.WindowsDesktop.App') {
        $parent = Join-Path $runtime $rel
        $null = [IO.Directory]::CreateDirectory($parent)
        Copy-Item -LiteralPath (Join-Path $Sdk "$rel\$version") -Destination $parent -Recurse -Force
    }
} else {
    # SHA-512 de windowsdesktop.files (win-x64, ZIP) en el manifiesto oficial de Microsoft.
    $index = Invoke-RestMethod -Uri 'https://dotnetcli.blob.core.windows.net/dotnet/release-metadata/10.0/releases.json'
    $release = $index.releases | Where-Object { $_.'release-version' -eq $version } | Select-Object -First 1
    $url = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/$version/windowsdesktop-runtime-$version-win-x64.zip"
    $zip = $release.windowsdesktop.files | Where-Object { $_.rid -eq 'win-x64' -and $_.url -eq $url } | Select-Object -First 1
    $sha = '081637c3a6da892d79d44b7590bbfb5d773788999b91b56dc3a944bc292f5c52a158861b3d71f685037702604aec89e48b2d938407d44b582eb80513de361a76'
    if ($zip.hash -ne $sha) { throw 'El manifiesto de Microsoft no coincide con la descarga prevista.' }
    $null = [IO.Directory]::CreateDirectory($componentes)
    $tmp = Join-Path $componentes ("runtime-" + [Guid]::NewGuid().ToString('N') + '.zip')
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $tmp
        if ((Get-FileHash -LiteralPath $tmp -Algorithm SHA512).Hash -ne $sha) {
            throw 'El SHA-512 del ZIP de .NET no coincide con el publicado por Microsoft.'
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        [IO.Compression.ZipFile]::ExtractToDirectory($tmp, $runtime)
    } finally {
        if ([IO.File]::Exists($tmp)) { Remove-Item -LiteralPath $tmp }
    }
}
ComprobarRuntimeRacha $runtime
Write-Output $runtime
