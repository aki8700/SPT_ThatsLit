$ErrorActionPreference = "Stop"

$pluginPath = Join-Path $PSScriptRoot "ThatsLitSyncPlugin.cs"
$versionMatch = Select-String -LiteralPath $pluginPath -Pattern 'public const string ModVersion = "([0-9.]+)"'
if (-not $versionMatch -or $versionMatch.Matches.Count -eq 0) {
    throw "Could not extract ModVersion from $pluginPath."
}
$version = $versionMatch.Matches[0].Groups[1].Value

$notifierPath = Join-Path $PSScriptRoot ".update_notifier"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($notifierPath, "$version`n", $utf8NoBom)
