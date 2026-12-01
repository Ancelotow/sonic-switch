# Tests, then publishes a self-contained single-file SonicSwitch.exe per architecture into dist\windows.
param([string[]]$Runtime = @('win-x64', 'win-arm64'))
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet test SonicSwitch.slnx -c Release
if ($LASTEXITCODE) { exit $LASTEXITCODE }
foreach ($rid in $Runtime) {
    $out = Join-Path $PSScriptRoot "..\dist\windows\$rid"
    dotnet publish src\SonicSwitch -c Release -r $rid --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    $exe = Join-Path $out 'SonicSwitch.exe'
    (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower() + "  SonicSwitch.exe" | Out-File "$exe.sha256" -Encoding ascii
    Write-Host "OK $exe"
}
