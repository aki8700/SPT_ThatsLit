$ErrorActionPreference = "Stop"

$pluginFile = Join-Path $PSScriptRoot "ThatsLitPlugin.cs"
$versionMatch = Select-String -LiteralPath $pluginFile -Pattern 'public const string ModVersion = "([0-9.]+)"'
if (-not $versionMatch -or $versionMatch.Matches.Count -eq 0) {
    throw "Could not extract ModVersion from $pluginFile."
}
$version = $versionMatch.Matches[0].Groups[1].Value

$coreDll = Join-Path $PSScriptRoot "bin\Release\net472\ThatsLit.Core.dll"
if (-not (Test-Path -LiteralPath $coreDll -PathType Leaf)) {
    throw "Missing build output: $coreDll. Build ThatsLit.Core in Release configuration before packaging."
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
$archivePath = Join-Path $PSScriptRoot "ThatsLit_${version}_SPT4.1.zip"
$stagingDir = Join-Path ([System.IO.Path]::GetTempPath()) ("ThatsLit_Pack_" + [System.Guid]::NewGuid().ToString("N"))

try {
    $coreDest = Join-Path $stagingDir "BepInEx\plugins\ThatsLit"
    New-Item -ItemType Directory -Path $coreDest -Force | Out-Null

    Copy-Item -LiteralPath $coreDll -Destination $coreDest -Force
    foreach ($file in $packedFiles) {
        Copy-Item -LiteralPath $file.FullName -Destination $coreDest -Force
    }

    if (Test-Path -LiteralPath $syncDll -PathType Leaf) {
        $syncDest = Join-Path $stagingDir "Optional_Fika_Sync\BepInEx\plugins\ThatsLit"
        New-Item -ItemType Directory -Path $syncDest -Force | Out-Null
        Copy-Item -LiteralPath $syncDll -Destination $syncDest -Force
        Write-Host "Included Optional_Fika_Sync: $syncDll"
    }
    else {
        Write-Warning "Optional Fika Sync DLL not found at $syncDll; packaging Core only."
    }

    if (Test-Path -LiteralPath $archivePath -PathType Leaf) {
        Remove-Item -LiteralPath $archivePath -Force
    }

    Compress-Archive -Path (Join-Path $stagingDir "*") -DestinationPath $archivePath -CompressionLevel Optimal -Force
    Write-Host "Created release archive: $archivePath"
}
finally {
    if (Test-Path -LiteralPath $stagingDir) {
        Remove-Item -LiteralPath $stagingDir -Recurse -Force
    }
}
