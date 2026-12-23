<#
.SYNOPSIS
Fails if any of the given DLLs and EXEs is for another processor.

.DESCRIPTION
Reads the machine field of each file's PE header. A .NET assembly that runs on
any processor passes.
#>
param(
    [Parameter(Mandatory)] [string[]] $Path,
    [Parameter(Mandatory)] [ValidateSet('x64', 'arm64')] [string] $Architecture
)
$ErrorActionPreference = 'Stop'
$wanted = @{ x64 = 'Amd64'; arm64 = 'Arm64' }[$Architecture]
$wrong = foreach ($file in $Path) {
    $reader = [Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead((Resolve-Path -LiteralPath $file).Path))
    $headers = $reader.PEHeaders
    $reader.Dispose()
    $machine = $headers.CoffHeader.Machine
    $anyProcessor = $machine -eq 'I386' -and $headers.CorHeader -and -not $headers.CorHeader.Flags.HasFlag([Reflection.PortableExecutable.CorFlags]::Requires32Bit)
    if ($machine -ne $wanted -and -not $anyProcessor) { "$file is for $machine" }
}
if ($wrong) { throw "Not for ${Architecture}:`n$($wrong -join "`n")" }
"All $($Path.Count) DLLs and EXEs are for $Architecture."
