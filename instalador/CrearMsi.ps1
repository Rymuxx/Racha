#requires -Version 7.2
# Ejecutar con pwsh en Windows x64. No descarga herramientas ni ejecuta el producto o su instalador.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Exe,
    [Parameter(Mandatory)][ValidatePattern('^(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,2})\.(0|[1-9][0-9]{0,4})$')][string]$Version,
    [Parameter(Mandatory)][string]$Salida
)
$ErrorActionPreference='Stop'
if (!$IsWindows -or ![Environment]::Is64BitProcess) { throw 'Usa PowerShell 7 x64 en Windows.' }
if (![IO.Path]::IsPathFullyQualified($Exe) -or ![IO.Path]::IsPathFullyQualified($Salida)) {
    throw 'Indica rutas absolutas para -Exe y -Salida.'
}
$v=[version]$Version
if ($v.Major -gt 255 -or $v.Minor -gt 255 -or $v.Build -gt 65535) { throw 'La versión máxima de MSI es 255.255.65535.' }
$file=Get-Item -LiteralPath $Exe
$Salida=[IO.Path]::GetFullPath($Salida)
if ($file.Extension -ne '.exe' -or $file.Length -le 0 -or $file.Length -gt [int]::MaxValue) { throw 'Se requiere un EXE de menos de 2 GiB.' }
if ([IO.Path]::GetExtension($Salida) -ne '.msi' -or (Test-Path -LiteralPath $Salida)) { throw 'Usa una ruta de salida .msi nueva.' }
$folder=[IO.Path]::GetDirectoryName($Salida)
$null=[IO.Directory]::CreateDirectory($folder)
$temp=Join-Path $folder ('.msi-' + [guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($temp)

# Mantener UpgradeCode y ComponentId al publicar nuevas versiones. ProductCode cambia
# en cada versión para que FindRelatedProducts pueda efectuar una actualización mayor.
$upgradeCode='{1AD45A21-7431-4DCE-BC6F-8C46E157E59D}'
$componentId='{B94FD735-4928-4557-9812-A08A5AFD2B78}'
function IdentificadorRacha([string]$Seed) {
    $data=[Text.Encoding]::UTF8.GetBytes("$upgradeCode|$Seed")
    [byte[]]$bytes=[Security.Cryptography.SHA256]::HashData($data)[0..15]
    $bytes[7]=0x80 -bor ($bytes[7] -band 15)
    $bytes[8]=0x80 -bor ($bytes[8] -band 63)
    return [guid]::new($bytes).ToString('B').ToUpperInvariant()
}
$productCode=IdentificadorRacha "producto-$Version"
$exeHash=(Get-FileHash -LiteralPath $Exe -Algorithm SHA256).Hash
$scriptHash=(Get-FileHash -LiteralPath $PSCommandPath -Algorithm SHA256).Hash
$packageCode=IdentificadorRacha "paquete-$Version-$exeHash-$scriptHash"

function LiberarRacha($obj) {
    if ($null -ne $obj -and [Runtime.InteropServices.Marshal]::IsComObject($obj)) {
        $null=[Runtime.InteropServices.Marshal]::FinalReleaseComObject($obj)
    }
}
function SqlRacha([string]$sql,$registro=$null) {
    $view=$db.OpenView($sql)
    try {
        if ($null -eq $registro) { $view.Execute() } else { $view.Execute($registro) }
    }
    catch { throw "Windows Installer no pudo ejecutar $sql. $($_.Exception.Message)" }
    finally { $view.Close(); LiberarRacha $view }
}
$inserts=@{}
$quote=[char]96
function TablaRacha([string]$tabla,[string]$campos,[string]$claves) {
    $columns=@()
    $defs=foreach($campo in $campos.Split(';')) {
        $nombre,$tipo=$campo.Trim() -split ' ',2
        $columns+="$quote$nombre$quote"
        "$quote$nombre$quote $tipo"
    }
    $keys=foreach($key in $claves.Split(',')) { "$quote$key$quote" }
    SqlRacha "CREATE TABLE $quote$tabla$quote ($($defs -join ', ') PRIMARY KEY $($keys -join ', '))"
    $inserts[$tabla]="INSERT INTO $quote$tabla$quote ($($columns -join ', ')) VALUES ($(('?, ' * $columns.Count).TrimEnd(',',' ')))"
}
function FilaRacha([string]$tabla,[object[]]$datos) {
    $rec=$installer.CreateRecord($datos.Count)
    try {
        for ($i=0; $i -lt $datos.Count; $i++) {
            $value=$datos[$i]
            if ($null -eq $value) { continue }
            $index=$i+1
            if ($value -is [IO.FileInfo]) { $rec.SetStream($index,$value.FullName) }
            elseif ($value -is [int]) { $rec.IntegerData($index)=$value }
            else { $rec.StringData($index)=[string]$value }
        }
        SqlRacha $inserts[$tabla] $rec
    } finally { LiberarRacha $rec }
}
function VerificarDatoRacha([string]$sql,[string]$expected) {
    $view=$db.OpenView($sql)
    $row=$null
    try {
        $view.Execute()
        $row=$view.Fetch()
        if ($null -eq $row -or $row.StringData(1) -cne $expected) { throw "Dato MSI incorrecto para $sql" }
    } finally { LiberarRacha $row; $view.Close(); LiberarRacha $view }
}

$installer=$db=$summary=$null
try {
    # Nombre interno idéntico a la clave primaria de File. El DDF no contiene rutas del equipo.
    $payload=Join-Path $temp 'Racha.exe'
    [IO.File]::Copy($file.FullName,$payload)
    [IO.File]::SetAttributes($payload,[IO.FileAttributes]::Normal)
    [IO.File]::SetLastWriteTime($payload,[datetime]::new(2000,1,1))
    [IO.File]::WriteAllLines((Join-Path $temp 'files.ddf'),@(
        '.OPTION EXPLICIT', '.Set CabinetNameTemplate=Racha.cab', '.Set DiskDirectoryTemplate=.',
        '.Set Cabinet=on', '.Set Compress=on', '.Set CompressionType=MSZIP',
        '.Set MaxDiskSize=0', '.Set MaxCabinetSize=0', '.Set MaxErrors=1', 'Racha.exe'
    ),[Text.Encoding]::ASCII)
    Push-Location -LiteralPath $temp
    try {
        $report=& "$env:SystemRoot\System32\makecab.exe" /V0 /F files.ddf 2>&1
        if ($LASTEXITCODE -ne 0) { throw "No se pudo crear el CAB. $report" }
    } finally { Pop-Location }
    $cab=Get-Item -LiteralPath (Join-Path $temp 'Racha.cab')
    $ico=Join-Path $temp 'Racha.ico'
    Add-Type -AssemblyName System.Drawing
    $icon=[Drawing.Icon]::ExtractAssociatedIcon($payload)
    if ($null -ne $icon) {
        $iconFile=[IO.File]::Create($ico)
        try { $icon.Save($iconFile) } finally { $iconFile.Dispose(); $icon.Dispose() }
    }

    $path=Join-Path $temp 'Racha.msi'
    $installer=New-Object -ComObject WindowsInstaller.Installer
    $db=$installer.OpenDatabase($path,3)
    [IO.File]::WriteAllLines((Join-Path $temp 'cp.idt'),@('','',('1252'+[char]9+'_ForceCodepage')),[Text.Encoding]::ASCII)
    $db.Import($temp,'cp.idt')
    $summary=$db.SummaryInformation(20)
    $summary.Property(1)=1252
    $summary.Property(2)='Installation Database'
    $summary.Property(3)="Racha $Version"
    $summary.Property(4)='Racha'
    $summary.Property(5)='Installer, MSI, Racha'
    $summary.Property(7)='x64;3082'
    $summary.Property(9)=$packageCode
    $summary.Property(14)=500
    $summary.Property(15)=10 # Binarios comprimidos, sin elevación.
    $summary.Property(18)='Racha'
    $summary.Property(19)=2
    $summary.Persist()
    LiberarRacha $summary
    $summary=$null

    TablaRacha 'Property' 'Property CHAR(72) NOT NULL;Value CHAR(0) NOT NULL LOCALIZABLE' 'Property'
    # ALLUSERS ausente = instalación por usuario. El MSI no habilita instalación global.
    $properties=[ordered]@{
        ProductName='Racha'; Manufacturer='Racha'; ProductCode=$productCode; UpgradeCode=$upgradeCode
        ProductVersion=$Version; ProductLanguage='3082'; ARPNOMODIFY='1'; INSTALLLEVEL='1'
        SecureCustomProperties='RACHA_PREV;RACHA_NEWER'
    }
    if ([IO.File]::Exists($ico)) {
        TablaRacha 'Icon' 'Name CHAR(72) NOT NULL;Data OBJECT NOT NULL' 'Name'
        FilaRacha 'Icon' @('Racha.ico',(Get-Item -LiteralPath $ico))
        $properties['ARPPRODUCTICON']='Racha.ico'
    }
    foreach ($pair in $properties.GetEnumerator()) { FilaRacha 'Property' @($pair.Key,$pair.Value) }

    TablaRacha 'Directory' 'Directory CHAR(72) NOT NULL;Directory_Parent CHAR(72);DefaultDir CHAR(255) NOT NULL LOCALIZABLE' 'Directory'
    FilaRacha 'Directory' @('TARGETDIR',$null,'SourceDir')
    FilaRacha 'Directory' @('LocalAppDataFolder','TARGETDIR','.')
    FilaRacha 'Directory' @('LocalPrograms','LocalAppDataFolder','Programs')
    FilaRacha 'Directory' @('RachaDir','LocalPrograms','Racha')
    FilaRacha 'Directory' @('ProgramMenuFolder','TARGETDIR','.')
    FilaRacha 'Directory' @('DesktopFolder','TARGETDIR','.')

    TablaRacha 'Component' 'Component CHAR(72) NOT NULL;ComponentId CHAR(38);Directory_ CHAR(72) NOT NULL;Attributes SHORT NOT NULL;Condition CHAR(255);KeyPath CHAR(72)' 'Component'
    # Componente x64 (256) con KeyPath en HKCU (4), para una instalación por usuario.
    FilaRacha 'Component' @('RachaApp',$componentId,'RachaDir',260,$null,'Instalada')
    TablaRacha 'Registry' 'Registry CHAR(72) NOT NULL;Root SHORT NOT NULL;Key CHAR(255) NOT NULL LOCALIZABLE;Name CHAR(255) LOCALIZABLE;Value CHAR(0) LOCALIZABLE;Component_ CHAR(72) NOT NULL' 'Registry'
    FilaRacha 'Registry' @('Instalada',1,'Software\Racha\Instalador','Version','[ProductVersion]','RachaApp')
    TablaRacha 'Feature' 'Feature CHAR(38) NOT NULL;Feature_Parent CHAR(38);Title CHAR(64) LOCALIZABLE;Description CHAR(255) LOCALIZABLE;Display SHORT;Level SHORT NOT NULL;Directory_ CHAR(72);Attributes SHORT NOT NULL' 'Feature'
    FilaRacha 'Feature' @('Principal',$null,'Racha','Captura local de partidas',1,1,'RachaDir',8)
    TablaRacha 'FeatureComponents' 'Feature_ CHAR(38) NOT NULL;Component_ CHAR(72) NOT NULL' 'Feature_,Component_'
    FilaRacha 'FeatureComponents' @('Principal','RachaApp')

    TablaRacha 'File' 'File CHAR(72) NOT NULL;Component_ CHAR(72) NOT NULL;FileName CHAR(255) NOT NULL LOCALIZABLE;FileSize LONG NOT NULL;Version CHAR(72);Language CHAR(20);Attributes SHORT;Sequence SHORT NOT NULL' 'File'
    $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($payload)
    $ver=$null
    if ($info.FileVersion) { $ver=($info.FileMajorPart,$info.FileMinorPart,$info.FileBuildPart,$info.FilePrivatePart) -join '.' }
    FilaRacha 'File' @('Racha.exe','RachaApp','Racha.exe',[int]$file.Length,$ver,$null,16384,1)
    TablaRacha 'Media' 'DiskId SHORT NOT NULL;LastSequence SHORT NOT NULL;DiskPrompt CHAR(64) LOCALIZABLE;Cabinet CHAR(255);VolumeLabel CHAR(32);Source CHAR(72)' 'DiskId'
    FilaRacha 'Media' @(1,1,$null,'#Racha.cab',$null,$null)
    $inserts['_Streams']='INSERT INTO _Streams (Name,Data) VALUES (?,?)'
    FilaRacha '_Streams' @('Racha.cab',$cab)

    TablaRacha 'Shortcut' 'Shortcut CHAR(72) NOT NULL;Directory_ CHAR(72) NOT NULL;Name CHAR(128) NOT NULL LOCALIZABLE;Component_ CHAR(72) NOT NULL;Target CHAR(72) NOT NULL;Arguments CHAR(255);Description CHAR(255) LOCALIZABLE;Hotkey SHORT;Icon_ CHAR(72);IconIndex SHORT;ShowCmd SHORT;WkDir CHAR(72);DisplayResourceDLL CHAR(255);DisplayResourceId SHORT;DescriptionResourceDLL CHAR(255);DescriptionResourceId SHORT' 'Shortcut'
    foreach ($loc in 'ProgramMenuFolder','DesktopFolder') {
        FilaRacha 'Shortcut' @("Link$loc",$loc,'Racha','RachaApp','[#Racha.exe]',$null,'Captura local de partidas',$null,$null,$null,1,'RachaDir',$null,$null,$null,$null)
    }
    # Nombre nulo solicita retirar solo el directorio si está vacío. Nada de comodines.
    TablaRacha 'RemoveFile' 'FileKey CHAR(72) NOT NULL;Component_ CHAR(72) NOT NULL;FileName CHAR(255) LOCALIZABLE;DirProperty CHAR(72) NOT NULL;InstallMode SHORT NOT NULL' 'FileKey'
    FilaRacha 'RemoveFile' @('DirectorioVacio','RachaApp',$null,'RachaDir',2)

    TablaRacha 'Upgrade' 'UpgradeCode CHAR(38) NOT NULL;VersionMin CHAR(20);VersionMax CHAR(20);Language CHAR(255);Attributes LONG NOT NULL;Remove CHAR(255);ActionProperty CHAR(72) NOT NULL' 'UpgradeCode,VersionMin,VersionMax,Language,Attributes'
    FilaRacha 'Upgrade' @($upgradeCode,$null,$Version,$null,0,$null,'RACHA_PREV')
    FilaRacha 'Upgrade' @($upgradeCode,$Version,$null,$null,2,$null,'RACHA_NEWER')
    TablaRacha 'LaunchCondition' 'Condition CHAR(255) NOT NULL;Description CHAR(255) NOT NULL LOCALIZABLE' 'Condition'
    FilaRacha 'LaunchCondition' @('Installed OR NOT RACHA_NEWER','Ya hay una versión más reciente de Racha en este equipo.')
    FilaRacha 'LaunchCondition' @('Installed OR NOT ALLUSERS','Instala Racha solo para tu cuenta de Windows.')
    FilaRacha 'LaunchCondition' @('Installed OR VersionNT64','Racha requiere Windows de 64 bits.')

    $basic=[ordered]@{ FindRelatedProducts=25; LaunchConditions=100; CostInitialize=800; FileCost=900; CostFinalize=1000 }
    $actions=[ordered]@{
        InstallValidate=1400; InstallInitialize=1500; RemoveExistingProducts=1501; ProcessComponents=1600
        UnpublishFeatures=1800; RemoveRegistryValues=2600; RemoveShortcuts=3200; RemoveFiles=3500
        InstallFiles=4000; CreateShortcuts=4500; WriteRegistryValues=5000; RegisterUser=6000
        RegisterProduct=6100; PublishFeatures=6300; PublishProduct=6400; InstallFinalize=6600
    }
    foreach ($table in 'InstallUISequence','InstallExecuteSequence') {
        TablaRacha $table 'Action CHAR(72) NOT NULL;Condition CHAR(255);Sequence SHORT' 'Action'
        foreach ($a in $basic.GetEnumerator()) { FilaRacha $table @($a.Key,$null,$a.Value) }
    }
    FilaRacha 'InstallUISequence' @('ExecuteAction',$null,1300)
    foreach ($a in $actions.GetEnumerator()) { FilaRacha 'InstallExecuteSequence' @($a.Key,$null,$a.Value) }
    $db.Commit()
    LiberarRacha $db
    $db=$installer.OpenDatabase($path,0)
    $summary=$db.SummaryInformation(0)
    if ($summary.Property(15) -ne 10 -or $summary.Property(7) -ne 'x64;3082') {throw 'Metadatos MSI no válidos.'}
    VerificarDatoRacha "SELECT Value FROM Property WHERE Property='ProductVersion'" $Version
    VerificarDatoRacha "SELECT Component_ FROM File WHERE File='Racha.exe'" 'RachaApp'
    VerificarDatoRacha "SELECT Name FROM _Streams WHERE Name='Racha.cab'" 'Racha.cab'
    VerificarDatoRacha 'SELECT Cabinet FROM Media' '#Racha.cab'
    VerificarDatoRacha "SELECT Target FROM Shortcut WHERE Directory_='DesktopFolder'" '[#Racha.exe]'
    VerificarDatoRacha "SELECT Target FROM Shortcut WHERE Directory_='ProgramMenuFolder'" '[#Racha.exe]'
    VerificarDatoRacha "SELECT VersionMax FROM Upgrade WHERE ActionProperty='RACHA_PREV'" $Version
    VerificarDatoRacha "SELECT VersionMin FROM Upgrade WHERE ActionProperty='RACHA_NEWER'" $Version
    LiberarRacha $summary
    $summary=$null
    LiberarRacha $db
    $db=$null
    [IO.File]::Copy($path,$Salida)
    Write-Output $Salida
} finally {
    LiberarRacha $summary
    LiberarRacha $db
    LiberarRacha $installer
    # Limpieza local limitada a esta carpeta temporal de compilación.
    $check=[IO.Path]::GetFullPath($temp)
    if ([IO.Path]::GetDirectoryName($check) -eq $folder -and [IO.Path]::GetFileName($check) -match '^\.msi-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $check -Recurse -Force
    }
}
