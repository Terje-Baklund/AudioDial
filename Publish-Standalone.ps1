param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "AudioDial.csproj"
$output = Join-Path $PSScriptRoot "publish\$Runtime"

& dotnet publish $project -c Release -r $Runtime --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None -p:DebugSymbols=false -o $output

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}
$published = Join-Path $output "AudioDial.exe"
$easyToFind = Join-Path $PSScriptRoot "AudioDial.exe"
try {
    Copy-Item -LiteralPath $published -Destination $easyToFind -Force -ErrorAction Stop
} catch [System.IO.IOException] {
    $easyToFind = Join-Path $PSScriptRoot ("AudioDial-Updated-" + (Get-Date -Format "yyyyMMdd-HHmmss") + ".exe")
    Copy-Item -LiteralPath $published -Destination $easyToFind -ErrorAction Stop
    Write-Warning "The project-folder AudioDial.exe is in use. The new build was saved under a different name."
}
Write-Host "Executable saved to $easyToFind"
Write-Host "Published copy saved to $published"
