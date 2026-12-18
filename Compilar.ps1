# Windows x64, SDK de .NET 10. Crea un ejecutable que usa el runtime de escritorio instalado.
param([string]$Dotnet = 'dotnet', [switch]$QA)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    function Publish-RachaPart([string]$Project,[string]$Output) {
        & $Dotnet publish $Project -c Release -r win-x64 --self-contained false -o $Output -p:PublishSingleFile=true -p:DebugType=None -p:EnableSingleFileAnalyzer=false "-p:QA=$QA"
        if ($LASTEXITCODE -ne 0) { throw "No se pudo compilar $Project" }
    }
    Publish-RachaPart 'engine/Racha.Capture.csproj' 'dist/motor'
    Publish-RachaPart 'media/Helper/Racha.Media.csproj' 'dist/media'
    Publish-RachaPart 'ui/Racha.csproj' $(if($QA){'dist/pruebas'}else{'dist/Racha'})
} finally { Pop-Location }
