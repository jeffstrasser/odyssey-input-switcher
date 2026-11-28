param(
    [Parameter(Mandatory = $true)]
    [string]$Installer,
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Architecture
)
$ErrorActionPreference = 'Stop'
foreach ($view in @([Microsoft.Win32.RegistryView]::Registry32, [Microsoft.Win32.RegistryView]::Registry64)) {
    $registry = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser, $view)
    try {
        $existing = $registry.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Uninstall\{29D7D90B-4F22-4F2E-AF74-476F234D7E42}_is1')
        if ($existing) {
            $existing.Dispose()
            throw 'An app installer registration already exists. Run this smoke test on a disposable test account.'
        }
    } finally { $registry.Dispose() }
}
if (!$Architecture) {
    $Architecture = 'win-x64'
    if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') {
        $Architecture = 'win-arm64'
    }
}
$installerPath = (Resolve-Path -LiteralPath $Installer).Path
$payload = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..\dist\$Architecture\ConnectedDisplayInputSelector.exe")).Path
$directory = Join-Path ([IO.Path]::GetTempPath()) ('display-selector-setup-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $directory | Out-Null
$app = Join-Path $directory 'app'
function Get-StartupCommand([string]$name = 'ConnectedDisplayInputSelector') {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
    if (!$key) { return $null }
    try { return $key.GetValue($name, $null) }
    finally { $key.Dispose() }
}
function Set-StartupCommand([string]$name, $command) {
    $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Microsoft\Windows\CurrentVersion\Run')
    try {
        if ($null -eq $command) { $key.DeleteValue($name, $false) }
        else { $key.SetValue($name, $command, [Microsoft.Win32.RegistryValueKind]::String) }
    } finally { $key.Dispose() }
}
$startupBefore = Get-StartupCommand
$legacyStartupBefore = Get-StartupCommand 'OdysseyInputSwitcher'
$settingsBefore = @{}
foreach ($folder in @('OdysseyInputSwitcher', 'ConnectedDisplayInputSelector')) {
    foreach ($name in @('inputs.json', 'preferences.json', 'input-names.json', 'input-visibility.json', 'monitor-profiles.json')) {
        $path = Join-Path (Join-Path $env:LOCALAPPDATA $folder) $name
        if (Test-Path -LiteralPath $path) { $settingsBefore[$path] = (Get-FileHash -LiteralPath $path).Hash }
    }
}
$installed = $false
$startupFixture = $false
try {
    $group = 'Connected Display Input Selector'
    $arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /TASKS=`"`" /DIR=`"$app`" /LOG=`"$directory\install.log`""
    $process = Start-Process -FilePath $installerPath -ArgumentList $arguments -PassThru
    if (!$process.WaitForExit(120000)) { Stop-Process -Id $process.Id; throw 'Installer timed out.' }
    if ($process.ExitCode -ne 0) { throw "Installer failed: $($process.ExitCode). See $directory\install.log" }
    $installed = $true
    $shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) "$group\Connected Display Input Selector.lnk"
    if (!(Test-Path -LiteralPath $shortcut)) { throw 'The renamed Start menu shortcut is missing.' }
    $installedKey = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey(
        'Software\Microsoft\Windows\CurrentVersion\Uninstall\{29D7D90B-4F22-4F2E-AF74-476F234D7E42}_is1')
    try {
        if (!$installedKey -or $installedKey.GetValue('DisplayName') -notlike 'Connected Display Input Selector*') {
            throw 'Installed apps does not show the new product name.'
        }
    } finally { if ($installedKey) { $installedKey.Dispose() } }
    $exe = Join-Path $app 'ConnectedDisplayInputSelector.exe'
    $shell = New-Object -ComObject WScript.Shell
    if ($shell.CreateShortcut($shortcut).TargetPath -ne $exe) { throw 'The shortcut targets an old executable name.' }
    if ((Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath $payload).Hash) {
        throw 'The installer selected the wrong native payload.'
    }
    if (!(Test-Path -LiteralPath (Join-Path $app 'README.md'))) { throw 'Installed README is missing.' }
    if ((Get-StartupCommand) -ne $startupBefore -or (Get-StartupCommand 'OdysseyInputSwitcher') -ne $legacyStartupBefore) {
        throw 'A fresh install changed unrelated startup registration.'
    }
    # Model an installed v5 payload without launching any monitor UI or invoking its APIs.
    $legacyExe = Join-Path $app 'OdysseyInputSwitcher.exe'
    Copy-Item -LiteralPath $payload -Destination $legacyExe
    $startupFixture = $true
    Set-StartupCommand 'ConnectedDisplayInputSelector' $null
    Set-StartupCommand 'OdysseyInputSwitcher' "`"$legacyExe`" --tray"
    $process = Start-Process -FilePath $installerPath -ArgumentList $arguments -PassThru
    if (!$process.WaitForExit(120000)) { Stop-Process -Id $process.Id; throw 'Reinstall timed out.' }
    if ($process.ExitCode -ne 0) { throw "Reinstall failed: $($process.ExitCode)." }
    if ((Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath $payload).Hash) {
        throw 'Reinstall changed the native payload unexpectedly.'
    }
    if (Test-Path -LiteralPath $legacyExe) { throw 'Upgrade left the old executable name installed.' }
    if ((Get-StartupCommand) -ne "`"$exe`" --tray" -or $null -ne (Get-StartupCommand 'OdysseyInputSwitcher')) {
        throw 'Upgrade did not migrate the old installed startup command to the renamed executable.'
    }
    $uninstaller = Join-Path $app 'unins000.exe'
    $process = Start-Process -FilePath $uninstaller -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=`"$directory\uninstall.log`"" -PassThru
    if (!$process.WaitForExit(120000)) { Stop-Process -Id $process.Id; throw 'Uninstall timed out.' }
    if ($process.ExitCode -ne 0) { throw "Uninstall failed: $($process.ExitCode)." }
    $deadline = (Get-Date).AddSeconds(30)
    while ((Test-Path -LiteralPath $uninstaller) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 200
    }
    if (Test-Path -LiteralPath $uninstaller) { throw 'Uninstaller did not finish self-removal.' }
    $installed = $false
    if (Test-Path -LiteralPath $exe) { throw 'Uninstall left the app executable behind.' }
    if ($null -ne (Get-StartupCommand) -or $null -ne (Get-StartupCommand 'OdysseyInputSwitcher')) {
        throw 'Uninstall left an installed startup command behind.'
    }
    foreach ($path in $settingsBefore.Keys) {
        if ((Get-FileHash -LiteralPath $path).Hash -ne $settingsBefore[$path]) {
            throw "Installer changed saved settings: $path"
        }
    }
    Write-Output "PASS: $Architecture native payload, branding, shortcut target, old-executable/startup migration, uninstall and settings preservation."
} finally {
    if ($startupFixture) {
        Set-StartupCommand 'ConnectedDisplayInputSelector' $startupBefore
        Set-StartupCommand 'OdysseyInputSwitcher' $legacyStartupBefore
    }
    if (!$installed) { Remove-Item -LiteralPath $directory -Recurse -Force }
    else { Write-Warning "Installation remains at $app; uninstall it before removing $directory." }
}
