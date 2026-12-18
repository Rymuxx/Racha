# Preparar una copia local de los componentes de OBS Studio usados por Racha.
# Las DLL y utilidades se copian sin parchear. No descarga ni instala aplicaciones.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Destino,
    [string]$Origen = (Join-Path $env:ProgramFiles 'obs-studio'),
    [string]$Terceros = '',
    [switch]$SoloBinarios
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not [IO.Path]::IsPathRooted($Destino)) { throw 'Usa una ruta de destino absoluta.' }
$Destino = [IO.Path]::GetFullPath($Destino)
$Origen = (Resolve-Path -LiteralPath $Origen).Path
$componentes = Join-Path $Destino 'componentes'
$obs = Join-Path $componentes 'obs-studio'
if ($Destino.StartsWith($Origen, [StringComparison]::OrdinalIgnoreCase)) { throw 'Usa una carpeta fuera de la instalacion de OBS.' }
$bin = 'bin\64bit'
$plugins = 'obs-ffmpeg','obs-nvenc','obs-x264','obs-qsv11','win-wasapi','obs-filters'
$ayudantes = 'obs-amf-test.exe','obs-qsv-test.exe','obs-nvenc-test.exe','obs-ffmpeg-mux.exe'
$dlls = @(
    'obs.dll','w32-pthreads.dll','libobs-d3d11.dll','libobs-winrt.dll',
    'avcodec-62.dll','avdevice-62.dll','avfilter-11.dll','avformat-62.dll','avutil-60.dll',
    'swresample-6.dll','swscale-9.dll','libx264-164.dll','librist.dll','srt.dll','zlib.dll'
)
$efectos = @(
    'area','bicubic_scale','bilinear_lowres_scale','color','default_rect','default',
    'deinterlace_base','deinterlace_blend_2x','deinterlace_blend','deinterlace_discard',
    'deinterlace_discard_2x','deinterlace_linear_2x','deinterlace_linear','deinterlace_yadif_2x',
    'deinterlace_yadif','format_conversion','lanczos_scale','opaque','premultiplied_alpha','repeat','solid'
)
$archivoObs = Get-Item -LiteralPath (Join-Path $Origen "$bin\obs.dll")
if ($archivoObs.VersionInfo.ProductVersion -ne '32.2.2') { throw 'Este paquete requiere OBS Studio 32.2.2 x64.' }
$permitidos = [Collections.Generic.List[string]]::new()
foreach ($item in ($dlls + $ayudantes)) { $permitidos.Add("$bin\$item") }
foreach ($nombre in $plugins) {
    $permitidos.Add("obs-plugins\64bit\$nombre.dll")
    foreach ($idioma in 'en-US','es-ES') { $permitidos.Add("data\obs-plugins\$nombre\locale\$idioma.ini") }
}
foreach ($efecto in $efectos) { $permitidos.Add("data\libobs\$efecto.effect") }
$permitidos.Add('data\obs-studio\license\gplv2.txt')
foreach ($rel in $permitidos) {
    if (-not (Test-Path -LiteralPath (Join-Path $Origen $rel) -PathType Leaf)) { throw "Falta $rel en $Origen." }
}
function Copy-RachaVerifiedFile([string]$SourceFile,[string]$DestinationFile) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($DestinationFile)) | Out-Null
    $hash = (Get-FileHash -LiteralPath $SourceFile -Algorithm SHA256).Hash
    if ([IO.File]::Exists($DestinationFile) -and (Get-FileHash -LiteralPath $DestinationFile -Algorithm SHA256).Hash -eq $hash) { return }
    [IO.File]::Copy($SourceFile, $DestinationFile, $true)
    if ((Get-FileHash -LiteralPath $DestinationFile -Algorithm SHA256).Hash -ne $hash) { throw "Copia incompleta de $SourceFile." }
}
foreach ($rel in $permitidos) {
    Copy-RachaVerifiedFile (Join-Path $Origen $rel) (Join-Path $obs $rel)
}
foreach ($item in $ayudantes) {
    Copy-RachaVerifiedFile (Join-Path $Origen "$bin\$item") (Join-Path $componentes $item)
}
Write-Output "OBS 32.2.2 listo. Se verificaron $($permitidos.Count + $ayudantes.Count) archivos en $componentes."
if ($SoloBinarios) { return }
if (-not $Terceros) {
    foreach ($rel in 'obs-fuentes\distro','Terceros-OBS','..\Terceros-OBS') {
        $ruta = Join-Path $PSScriptRoot $rel
        if (Test-Path -LiteralPath (Join-Path $ruta 'SHA256SUMS.txt') -PathType Leaf) { $Terceros = $ruta; break }
    }
}
if (-not $Terceros) { throw 'Indica -Terceros con la ruta de Terceros-OBS que acompana al paquete.' }
$salida = Join-Path $Destino 'Terceros-OBS'
$indice = Join-Path $Terceros 'SHA256SUMS.txt'
if ((Get-FileHash -LiteralPath $indice).Hash -ne '684F65837B7960A022041DF3754C22C297478D06282EDFF5D615A1405274BEBB') {
    throw 'El indice de las fuentes y licencias difiere del paquete verificado.'
}
foreach ($linea in (Get-Content -LiteralPath $indice)) {
    if ($linea -notmatch '^([0-9A-F]{64})  (.+)$') { throw 'Indice no valido.' }
    $esperado = $Matches[1]
    $rel = $Matches[2]
    $fuente = Join-Path $Terceros $rel
    if ((Get-FileHash -LiteralPath $fuente).Hash -ne $esperado) { throw "Archivo fuente alterado: $rel" }
    Copy-RachaVerifiedFile $fuente (Join-Path $salida $rel)
}
Copy-RachaVerifiedFile $indice (Join-Path $salida 'SHA256SUMS.txt')
foreach ($linea in (Get-Content -LiteralPath (Join-Path $salida 'OBS-SHA256.txt'))) {
    if ($linea -notmatch '^([0-9A-F]{64})  (.+)$') { throw 'Indice de OBS no valido.' }
    $archivo = Join-Path $obs $Matches[2]
    if ((Get-FileHash -LiteralPath $archivo).Hash -ne $Matches[1]) { throw "El archivo $archivo no coincide con OBS 32.2.2 x64 oficial." }
}
Write-Output "Licencias y fuentes comprimidas verificadas en $salida."
