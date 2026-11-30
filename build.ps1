# Compila Loadgauge.exe con el compilador de C# que trae Windows (.NET Framework 4.x).
# No necesita Visual Studio.   Uso:  powershell -ExecutionPolicy Bypass -File build.ps1
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw 'No se encontró csc.exe (.NET Framework 4).' }

$ref = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$httpDll = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8\System.Net.Http.dll'
if (-not (Test-Path $httpDll)) { $httpDll = Join-Path $ref 'System.Net.Http.dll' }

$icon = Join-Path $root 'data\app.ico'
$iconArg = @(); if (Test-Path $icon) { $iconArg = @("/win32icon:$icon") }

$manifest = Join-Path $root 'data\app.manifest'
$manifestArg = @(); if (Test-Path $manifest) { $manifestArg = @("/win32manifest:$manifest") }

$sources = (Get-ChildItem (Join-Path $root 'src') -Filter *.cs).FullName
& $csc /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 `
    "/out:$(Join-Path $root 'Loadgauge.exe')" @iconArg @manifestArg `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/r:$httpDll" `
    $sources
if ($LASTEXITCODE -ne 0) { throw "Error de compilación ($LASTEXITCODE)" }
Get-Item (Join-Path $root 'Loadgauge.exe') | Select-Object Name, Length, LastWriteTime
