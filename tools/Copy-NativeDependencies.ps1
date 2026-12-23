<#
.SYNOPSIS
Copies a native DLL and every DLL it needs beyond Windows itself, and lists them.

.DESCRIPTION
Follows 'dumpbin /dependents' from the given library. Each name is looked for
beside the library, in Visual Studio's redistributable Visual C++ runtime, in
the Swift folders on PATH, then in System32. Other PATH folders are ignored:
many tools carry their own copies of the Visual C++ runtime. DLLs found in
System32 are listed and not copied. Fails if any DLL to ship is for another
processor.
#>
param(
    [Parameter(Mandatory)] [string] $Library,
    [Parameter(Mandatory)] [string] $Destination,
    [ValidateSet('x64', 'arm64')] [string] $Architecture = 'x64'
)
$ErrorActionPreference = 'Stop'

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$machine = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture
$dumpbin = & $vswhere -latest -products * -find "VC\Tools\MSVC\**\bin\Host$machine\$machine\dumpbin.exe" | Select-Object -Last 1
if (-not $dumpbin) { throw 'dumpbin.exe was not found. Install the Visual C++ build tools.' }

$libraryPath = (Resolve-Path $Library).Path
$visualC = & $vswhere -latest -products * -find "VC\Redist\MSVC\**\$Architecture\Microsoft.VC*.CRT\vcruntime140.dll" |
    Where-Object { $_ -notmatch '\\onecore\\' } | Select-Object -Last 1
if (-not $visualC) { throw 'The redistributable Visual C++ runtime was not found.' }
$folders = @(Split-Path $libraryPath; Split-Path $visualC) +
    @($env:PATH -split ';' | Where-Object { $_ -match '\\Swift\\' }) +
    @(Join-Path $env:SystemRoot 'System32')
$found = [ordered]@{ (Split-Path $libraryPath -Leaf) = $libraryPath }
$fromWindows = [System.Collections.Generic.SortedSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$queue = [System.Collections.Generic.Queue[string]]::new()
$queue.Enqueue($libraryPath)

while ($queue.Count) {
    $output = & $dumpbin /nologo /dependents $queue.Dequeue()
    if ($LASTEXITCODE) { throw "dumpbin failed: $output" }
    foreach ($name in $output | Select-String '^\s+(\S+\.dll)\s*$' | ForEach-Object { $_.Matches[0].Groups[1].Value }) {
        if ($found.Contains($name) -or $fromWindows.Contains($name)) { continue }
        # API sets are names the loader maps to system DLLs, not files.
        $path = if ($name -notmatch '^(api|ext)-ms-') {
            $folders | ForEach-Object { Join-Path $_ $name } | Where-Object { Test-Path $_ } | Select-Object -First 1
        }
        if (-not $path) {
            if ($name -notmatch '^(api|ext)-ms-') { throw "$name was not found." }
            [void] $fromWindows.Add($name)
        } elseif ($path.StartsWith($env:SystemRoot, [StringComparison]::OrdinalIgnoreCase)) {
            [void] $fromWindows.Add($name)
        } else {
            $found[$name] = $path
            $queue.Enqueue($path)
        }
    }
}

& "$PSScriptRoot/Test-Architecture.ps1" -Path @($found.Values) -Architecture $Architecture
New-Item -ItemType Directory -Force $Destination | Out-Null
Copy-Item -Path @($found.Values) -Destination $Destination -Force

$files = @($found.Values | Get-Item | Sort-Object Length -Descending)
'Files to ship:'
$files | ForEach-Object { '{0,14:N0}  {1}  ({2})' -f $_.Length, $_.Name, $_.DirectoryName }
'{0,14:N0}  total, {1} files' -f ($files | Measure-Object Length -Sum).Sum, $files.Count
''
"From Windows: $($fromWindows -join ', ')"
