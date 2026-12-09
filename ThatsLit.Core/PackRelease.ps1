param(
    [switch]$AllowMissingSync
)

$ErrorActionPreference = "Stop"

$pluginFile = Join-Path $PSScriptRoot "ThatsLitPlugin.cs"
$csprojFile = Join-Path $PSScriptRoot "ThatsLit.Core.csproj"
$notifierFile = Join-Path $PSScriptRoot ".update_notifier"

$versionMatch = Select-String -LiteralPath $pluginFile -Pattern 'public const string ModVersion = "([0-9.]+)"'
if (-not $versionMatch -or $versionMatch.Matches.Count -eq 0) {
    throw "Could not extract ModVersion from $pluginFile."
}
$version = $versionMatch.Matches[0].Groups[1].Value

[xml]$csprojXml = Get-Content -LiteralPath $csprojFile -Raw
$csprojVersion = $csprojXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($csprojVersion -ne $version) {
    throw "Version mismatch: ThatsLitPlugin.cs is '$version' but ThatsLit.Core.csproj is '$csprojVersion'."
}

if (Test-Path -LiteralPath $notifierFile -PathType Leaf) {
    $notifierRaw = Get-Content -LiteralPath $notifierFile -Raw
    $notifierVersion = if ($null -ne $notifierRaw) { $notifierRaw.Trim() } else { "" }
    if ($notifierVersion -ne $version) {
        throw "Version mismatch: ThatsLitPlugin.cs is '$version' but .update_notifier is '$notifierVersion'."
    }
}

$coreDll = Join-Path $PSScriptRoot "bin\Release\net472\ThatsLit.Core.dll"
if (-not (Test-Path -LiteralPath $coreDll -PathType Leaf)) {
    throw "Missing build output: $coreDll. Build ThatsLit.Core in Release configuration before packaging."
}

$coreVersionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($coreDll)
$coreDllVersion = $coreVersionInfo.FileVersion
if (-not $coreDllVersion -or ($coreDllVersion -ne $version -and -not $coreDllVersion.StartsWith("$version."))) {
    throw "Stale DLL detected: expected version '$version' but $coreDll has FileVersion '$coreDllVersion'. Rebuild in Release configuration."
}

$packedDir = Join-Path $PSScriptRoot "Packed"
if (-not (Test-Path -LiteralPath $packedDir -PathType Container)) {
    throw "Missing Packed directory: $packedDir."
}

$packedFiles = Get-ChildItem -LiteralPath $packedDir -File
if ($packedFiles.Count -eq 0) {
    throw "No files found in $packedDir."
}

$syncDll = Join-Path $PSScriptRoot "..\ThatsLit.Sync\bin\Release\net472\ThatsLit.Sync.dll"
$syncReadme = Join-Path $PSScriptRoot "..\ThatsLit.Sync\README_FIKA_SYNC.txt"
$licenseFile = Join-Path $PSScriptRoot "..\LICENSE"
$readmeFile = Join-Path $PSScriptRoot "..\README.md"
foreach ($required in $syncReadme, $licenseFile, $readmeFile) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) {
        throw "Missing release file: $required."
    }
}
$archivePath = Join-Path $PSScriptRoot "ThatsLit_${version}_SPT4.1.zip"
$stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ThatsLit_Pack_" + [System.Guid]::NewGuid().ToString("N"))

try {
    $coreDest = Join-Path $stagingDir "BepInEx\plugins\ThatsLit"
    New-Item -ItemType Directory -Path $coreDest -Force | Out-Null

    Copy-Item -LiteralPath $coreDll -Destination $coreDest -Force
    foreach ($file in $packedFiles) {
        Copy-Item -LiteralPath $file.FullName -Destination $coreDest -Force
    }
    Copy-Item -LiteralPath $licenseFile -Destination $coreDest -Force
    Copy-Item -LiteralPath $licenseFile -Destination $stagingDir -Force
    Copy-Item -LiteralPath $readmeFile -Destination $stagingDir -Force

    if (Test-Path -LiteralPath $syncDll -PathType Leaf) {
        $syncDllFullPath = (Resolve-Path -LiteralPath $syncDll).ProviderPath
        $syncVersionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($syncDllFullPath)
        $syncDllVersion = $syncVersionInfo.FileVersion
        if (-not $syncDllVersion -or ($syncDllVersion -ne $version -and -not $syncDllVersion.StartsWith("$version."))) {
            throw "Stale Sync DLL detected: expected version '$version' but $syncDllFullPath has FileVersion '$syncDllVersion'. Rebuild ThatsLit.Sync in Release configuration."
        }
        $syncDest = Join-Path $stagingDir "Optional_Fika_Sync\BepInEx\plugins\ThatsLit"
        New-Item -ItemType Directory -Path $syncDest -Force | Out-Null
        Copy-Item -LiteralPath $syncDllFullPath -Destination $syncDest -Force
        Copy-Item -LiteralPath $syncReadme -Destination (Join-Path $stagingDir "Optional_Fika_Sync") -Force
        Write-Host "Included Optional_Fika_Sync: $syncDllFullPath"
    }
    elseif ($AllowMissingSync) {
        Write-Warning "Optional Fika Sync DLL not found at $syncDll; packaging Core only (-AllowMissingSync)."
    }
    else {
        throw "Missing optional Fika Sync DLL: $syncDll. Build ThatsLit.Sync in Release configuration, or re-run with -AllowMissingSync to package Core only."
    }

    if (Test-Path -LiteralPath $archivePath -PathType Leaf) {
        Remove-Item -LiteralPath $archivePath -Force
    }

    # Compress-Archive on Windows PowerShell 5.1 writes "\" into entry names; write "/" explicitly.
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::Open($archivePath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $root = (Get-Item -LiteralPath $stagingDir).FullName
        foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File) {
            $entryName = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entryName, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally {
        $zip.Dispose()
    }
    Write-Host "Created release archive: $archivePath"
}
finally {
    if (Test-Path -LiteralPath $stagingDir) {
        Remove-Item -LiteralPath $stagingDir -Recurse -Force
    }
}
