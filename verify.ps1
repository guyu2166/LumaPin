param([switch]$Live)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (!(Test-Path -LiteralPath $compiler)) { $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
    $spec=@(
        @{Name='CaptureTests';Entry='CaptureTests'},
        @{Name='EditorTest';Entry='LumaPin.EditorTest'},
        @{Name='Integration';Entry='Integration'},
        @{Name='Lifecycle';Entry='Lifecycle'},
        @{Name='Shutdown';Entry='Shutdown'},
        @{Name='SaveTests';Entry='SaveTests'}
    )
    if($Live){
        $spec+=@(@{Name='PinTest';Entry='PinTest'},@{Name='Live';Entry='Live'})
    }
    foreach ($item in $spec) {
        $name=$item.Name
        $exe="tests\$name.exe"
        & $compiler /nologo /codepage:65001 /optimize+ /target:exe /win32manifest:src\app.manifest /win32icon:src\LumaPin.ico "/main:$($item.Entry)" "/out:$exe" src\*.cs "tests\$name.cs"
        if ($LASTEXITCODE) { throw "Compilation failed: $name" }
        $lines = & ".\$exe"
        $result=$LASTEXITCODE
        $lines | Set-Content -LiteralPath "tests\$name.log" -Encoding UTF8
        $tests=@($lines | Where-Object {$_ -match '^(?:PASS[: ]|OK )' -and $_ -notmatch '^PASS total'}).Length
        if ($name -eq 'Live' -or $result) { $lines }
        if ($result) { throw "Verification failed: $name" }
        if ($name -eq "Live") { Write-Output "Live smoke test passed" } else { Write-Output "$name passed ($tests individual checks)" }
    }
} finally {Pop-Location}
