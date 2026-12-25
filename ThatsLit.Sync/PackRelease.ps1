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
    $notifierRaw = Get-Content -LiteralPath $notifierPath -Raw
    $notifierVersion = if ($null -ne $notifierRaw) { $notifierRaw.Trim() } else { "" }
    if ($notifierVersion -ne $version) {
        throw "Version mismatch: ThatsLitSyncPlugin.cs is '$version' but .update_notifier is '$notifierVersion'."
    }
}

$assembly = Join-Path $PSScriptRoot "bin\Release\net10.0\ThatsLit.Sync.dll"
if (-not (Test-Path -LiteralPath $assembly -PathType Leaf)) {
    throw "Build ThatsLit.Sync in Release configuration before packaging ($assembly not found)."
}

$fileVersionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($assembly)
$dllVersion = $fileVersionInfo.FileVersion
if (-not $dllVersion -or ($dllVersion -ne $version -and -not $dllVersion.StartsWith("$version."))) {
    throw "Stale DLL detected: expected version '$version' but $assembly has FileVersion '$dllVersion'. Rebuild in Release configuration."
}

$archive = Join-Path $PSScriptRoot "ThatsLitSync_${version}_Fika3.0.zip"
if (Test-Path -LiteralPath $archive -PathType Leaf) {
    Remove-Item -LiteralPath $archive -Force
}

$stagingRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ThatsLitSync_Pack_" + [System.Guid]::NewGuid().ToString("N"))
$stagingPluginDir = Join-Path $stagingRoot "BepInEx\plugins\ThatsLit"
try {
    New-Item -ItemType Directory -Path $stagingPluginDir -Force | Out-Null
    Copy-Item -LiteralPath $assembly -Destination $stagingPluginDir -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "..\LICENSE") -Destination $stagingPluginDir -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot "README_FIKA_SYNC.txt") -Destination $stagingPluginDir -Force
    # Compress-Archive on Windows PowerShell 5.1 writes "\" into entry names; write "/" explicitly.
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::Open($archive, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $root = (Get-Item -LiteralPath $stagingRoot).FullName
        foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
            $entryName = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally {
        $zip.Dispose()
    }
    Write-Host "Packed $archive (v$version)"
}
finally {
    if (Test-Path -LiteralPath $stagingRoot) {
        Remove-Item -LiteralPath $stagingRoot -Recurse -Force
    }
}
