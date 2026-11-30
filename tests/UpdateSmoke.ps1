param(
    [Parameter(Mandatory = $true)]
    [string]$PublishedExecutable
)
$ErrorActionPreference = 'Stop'
$published = (Resolve-Path -LiteralPath $PublishedExecutable).Path
$fixture = Join-Path $PSScriptRoot 'bin\Release\net10.0-windows\SwitcherTests.exe'
if (!(Test-Path -LiteralPath $fixture)) { throw 'Run the Release hardware-free tests first.' }
$id = [Guid]::NewGuid().ToString('N')
$stage = Join-Path $env:LOCALAPPDATA "ConnectedDisplayInputSelector\updates\$id"
$target = Join-Path (Split-Path $fixture) "update-smoke-$id.exe"
$receipt = "$target.restarted"
$legacyBackup = "$target.update-backup"
$previousBackup = "$target.update-backup.$([Guid]::NewGuid().ToString('N'))"
$currentBackup = "$target.update-backup.$id"
$helper = $null
try {
    New-Item -ItemType Directory -Path $stage | Out-Null
    Copy-Item -LiteralPath $published -Destination (Join-Path $stage 'installer.exe')
    Copy-Item -LiteralPath $fixture -Destination (Join-Path $stage 'payload.exe')
    Set-Content -LiteralPath $target -Value 'Previous executable'
    Set-Content -LiteralPath $legacyBackup -Value 'Legacy backup'
    Set-Content -LiteralPath $previousBackup -Value 'Earlier backup'
    $helper = Start-Process -FilePath (Join-Path $stage 'installer.exe') `
        -ArgumentList "--apply-update 2147483647 `"$target`" `"$stage`"" -PassThru
    if (!$helper.WaitForExit(30000)) { throw 'Published installer did not exit.' }
    $deadline = (Get-Date).AddSeconds(30)
    while (!(Test-Path -LiteralPath $receipt) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 100
    }
    if (!(Test-Path -LiteralPath $receipt)) { throw 'Updated executable did not restart and complete cleanup.' }
    if (Test-Path -LiteralPath $stage) { throw 'Restarted executable did not remove the staging directory.' }
    if (Test-Path -LiteralPath $currentBackup) { throw 'Successful installation retained its backup.' }
    if ((Get-Content -LiteralPath $legacyBackup -Raw).Trim() -ne 'Legacy backup' -or
        (Get-Content -LiteralPath $previousBackup -Raw).Trim() -ne 'Earlier backup') {
        throw 'Installation changed an existing backup.'
    }
    if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $fixture).Hash) {
        throw 'Installed bytes do not match the staged executable.'
    }
    Write-Output 'PASS: published installer replaces, restarts, and cleans up. No monitor APIs invoked.'
} finally {
    if ($null -ne $helper -and !$helper.HasExited) { Stop-Process -Id $helper.Id }
    foreach ($file in @($target, $receipt, $legacyBackup, $previousBackup, $currentBackup, "$target.update-new")) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force }
    }
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
