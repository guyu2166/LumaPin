param([string]$OutFile = "LumaPin.exe")
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
 $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
 if (!(Test-Path -LiteralPath $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
 & $compiler /nologo /codepage:65001 /target:exe /out:build\Icon.exe /r:System.Drawing.dll build\Icon.cs
 if ($LASTEXITCODE) { throw "Error building icon." }
 & .\build\Icon.exe
 if ($LASTEXITCODE) { throw "Error writing icon." }
 & $compiler /nologo /codepage:65001 /optimize+ /platform:anycpu /target:winexe "/out:$OutFile" /win32manifest:src\app.manifest /win32icon:src\LumaPin.ico /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Core.dll /r:System.Xml.dll src\*.cs
 if ($LASTEXITCODE) { throw "Error building LumaPin." }
 Get-Item -LiteralPath $OutFile | Select-Object FullName,Length,LastWriteTime
} finally { Pop-Location }
