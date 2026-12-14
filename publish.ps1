param(
    [ValidateSet("Publish", "NewVersion", "Update")]
    [string]$Command = "Publish",
    [string]$Email = "",
    [string]$Password = ""
)

$ErrorActionPreference = "Stop"

$projectFile = Join-Path $PSScriptRoot "StaggeredDispatch.csproj"
$configFile = Join-Path $PSScriptRoot "Properties\PublishConfiguration.xml"
$buildDll = Join-Path $PSScriptRoot "bin\Release\netstandard2.1\StaggeredDispatch.dll"
$publishContentFolder = Join-Path $PSScriptRoot "obj\PublishContent"

if ($Command -ne "Update") {
    Write-Host "Building StaggeredDispatch (Release)..." -ForegroundColor Cyan
    & dotnet build $projectFile -c Release
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }

    if (-not (Test-Path $buildDll)) {
        throw "Built DLL not found at: $buildDll"
    }

    if (Test-Path $publishContentFolder) {
        Remove-Item $publishContentFolder -Recurse -Force
    }
    New-Item -ItemType Directory -Path $publishContentFolder -Force | Out-Null
    Copy-Item $buildDll (Join-Path $publishContentFolder "StaggeredDispatch.dll") -Force
}

$modPublisher = [System.Environment]::GetEnvironmentVariable("CSII_MODPUBLISHERPATH", "User")
if (-not $modPublisher -or -not (Test-Path $modPublisher)) {
    $modPublisher = "E:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\ModPublisher\ModPublisher.exe"
}

if (-not (Test-Path $modPublisher)) {
    throw "ModPublisher.exe not found at: $modPublisher"
}

if (-not (Test-Path $configFile)) {
    throw "PublishConfiguration.xml not found at: $configFile"
}

$env:DOTNET_ROLL_FORWARD = "Major"

$publisherArgs = @($Command, $configFile)
if ($Command -ne "Update") {
    $publisherArgs += @("-c", $publishContentFolder)
}
$publisherArgs += "-v"

if ($Email -and $Password) {
    $publisherArgs += @("--noAutoLogin", "-e", $Email, "-p", $Password)
}

Write-Host "Running ModPublisher ($Command)..." -ForegroundColor Cyan
& $modPublisher @publisherArgs
exit $LASTEXITCODE
