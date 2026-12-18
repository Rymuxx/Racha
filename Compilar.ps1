# Windows x64, SDK de .NET 10. Crea una copia local o los apphost del paquete portátil.
param([string]$Dotnet = 'dotnet', [switch]$QA, [switch]$Portable, [string]$Version="2.1.0")
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    function Publish-RachaPart([string]$Project,[string]$Output,[string]$Runtime) {
        $params=@("-p:Version=$Version","-p:QA=$QA","-p:PortableRacha=$Portable")
        if($Portable){ $params+=@('-p:AppHostDotNetSearch=AppRelative',"-p:AppHostRelativeDotNet=$Runtime") }
        & $Dotnet publish $Project -c Release -r win-x64 --self-contained false -o $Output -p:PublishSingleFile=true -p:DebugType=None -p:EnableSingleFileAnalyzer=false -p:NuGetAudit=false @params
        if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar $Project" }
    }
    Publish-RachaPart 'engine/Racha.Capture.csproj' 'dist/motor' 'runtime'
    Publish-RachaPart 'media/Helper/Racha.Media.csproj' 'dist/media' 'runtime'
    Publish-RachaPart 'ui/Racha.csproj' $(if($QA){'dist/pruebas'}else{'dist/Racha'}) 'componentes\runtime'
} finally { Pop-Location }
