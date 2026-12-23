<#
.SYNOPSIS
Readies the desktop of GitHub's Windows 11 machine for the tests that drive the app.

.DESCRIPTION
Windows opens there with its first-run privacy page over the whole screen,
which takes every key and click. This closes it and makes the screen
1920 x 1080. Something there also starts wsl.exe from time to time, which opens
a terminal over the app to ask to be installed, so this keeps it from starting.
For a machine that is thrown away; do not run it on a PC.
#>
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This is for GitHub''s machines only.' }

$policy = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OOBE'
New-Item $policy -Force | Out-Null
Set-ItemProperty $policy DisablePrivacyExperience 1 -Type DWord
$firstRun = 'WWAHost', 'CloudExperienceHostBroker', 'UserOOBEBroker', 'WebExperienceHostApp'
Get-Process $firstRun -ErrorAction SilentlyContinue | ForEach-Object { "Closing $($_.Name)"; $_ | Stop-Process -Force -ErrorAction Continue }

# The Set-DisplayResolution command is only in Windows Server.
$user32 = Add-Type -Name User32 -Namespace Glassine -PassThru -MemberDefinition '[DllImport("user32.dll")] public static extern int ChangeDisplaySettingsW(byte[] mode, int flags);'
$mode = [byte[]]::new(220) # a DEVMODEW: its size, which fields are set, width, height
[BitConverter]::GetBytes([int16] 220).CopyTo($mode, 68)
[BitConverter]::GetBytes(0x180000).CopyTo($mode, 72)
[BitConverter]::GetBytes(1920).CopyTo($mode, 172)
[BitConverter]::GetBytes(1080).CopyTo($mode, 176)
$result = $user32::ChangeDisplaySettingsW($mode, 0)
if ($result) { throw "The screen size could not be set: $result" }

# Windows starts the program named here in place of wsl.exe. This one shows nothing and ends at once.
$instead = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\wsl.exe'
New-Item $instead -Force | Out-Null
Set-ItemProperty $instead Debugger "$env:SystemRoot\System32\systray.exe"
Get-Process wsl -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Process wsl.exe
Start-Sleep 5
if (Get-Process wsl -ErrorAction SilentlyContinue) { Write-Warning 'wsl.exe can still open a window over the app.' } else { 'wsl.exe no longer opens a window.' }

Start-Sleep 3
'Windows still open:'
Get-Process | Where-Object MainWindowHandle -ne 0 | Format-Table Name, MainWindowTitle
