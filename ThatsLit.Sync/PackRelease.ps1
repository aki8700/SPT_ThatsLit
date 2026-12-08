$ErrorActionPreference = "Stop"

$pluginPath = Join-Path $PSScriptRoot "ThatsLitSyncPlugin.cs"
$csprojPath = Join-Path $PSScriptRoot "ThatsLit.Sync.csproj"
$notifierPath = Join-Path $PSScriptRoot ".update_notifier"

$versionMatch = Select-String -LiteralPath $pluginPath -Pattern 'public const string ModVersion = "([0-9.]+)"'
if (-not $versionMatch -or $versionMatch.Matches.Count -eq 0) {
    throw "Could not extract ModVersion from $pluginPath."
}
$version = $versionMatch.Matches[0].Groups[1].Value

[xml]$csprojXml = Get-Content -LiteralPath $csprojPath -Raw
$csprojVersion = $csprojXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($csprojVersion -ne $version) {
    throw "Version mismatch: ThatsLitSyncPlugin.cs is '$version' but ThatsLit.Sync.csproj is '$csprojVersion'."
}

if (Test-Path -LiteralPath $notifierPath -PathType Leaf) {
    $notifierVersion = (Get-Content -LiteralPath $notifierPath -Raw).Trim()
    if ($notifierVersion -ne $version) {
        throw "Version mismatch: ThatsLitSyncPlugin.cs is '$version' but .update_notifier is '$notifierVersion'."
    }
}

$assembly = Join-Path $PSScriptRoot "bin\Release\net472\ThatsLit.Sync.dll"
if (-not (Test-Path -LiteralPath $assembly -PathType Leaf)) {
    throw "Build ThatsLit.Sync in Release configuration before packaging ($assembly not found)."
}

$fileVersionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($assembly)
$dllVersion = $fileVersionInfo.FileVersion
if (-not $dllVersion -or ($dllVersion -ne $version -and -not $dllVersion.StartsWith("$version."))) {
    throw "Stale DLL detected: expected version '$version' but $assembly has FileVersion '$dllVersion'. Rebuild in Release configuration."
}

$archive = Join-Path $PSScriptRoot "ThatsLitSync_${version}_SPT4.1.zip"
if (Test-Path -LiteralPath $archive -PathType Leaf) {
    Remove-Item -LiteralPath $archive -Force
}

$stagingRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ThatsLitSync_Pack_" + [System.Guid]::NewGuid().ToString("N"))
$stagingPluginDir = Join-Path $stagingRoot "BepInEx\plugins\ThatsLit"
try {
    New-Item -ItemType Directory -Path $stagingPluginDir -Force | Out-Null
    Copy-Item -LiteralPath $assembly -Destination $stagingPluginDir -Force
    Compress-Archive -Path (Join-Path $stagingRoot "BepInEx") -DestinationPath $archive -CompressionLevel Optimal -Force
    Write-Host "Packed $archive (v$version)"
}
finally {
    if (Test-Path -LiteralPath $stagingRoot) {
        Remove-Item -LiteralPath $stagingRoot -Recurse -Force
    }
}
