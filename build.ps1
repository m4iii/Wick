param([switch]$Test)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.build'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
    dotnet publish Wick.csproj -c Release -o dist -p:PublishSingleFile=true -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    if ($Test) {
        $p=Start-Process -FilePath .\dist\Wick.exe -ArgumentList '--test' -WindowStyle Hidden -PassThru -Wait
        Get-Content .\work\test.log -Encoding UTF8
        if ($p.ExitCode -ne 0) { throw 'Checks failed' }
    }
} finally { Pop-Location }
