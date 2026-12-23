<#
.SYNOPSIS
Publishes the app in one or more forms and lists what each holds.

.DESCRIPTION
framework      Needs .NET and the Windows App Runtime installed.
trimmed        Carries both, trimmed, compiled ahead with ReadyToRun.
aot            Native AOT, carrying the Windows App SDK.
aot-framework  Native AOT, needing the Windows App Runtime installed, as in the Store.

Set GlassineNativeDir to the folder of native Markdown DLLs to include them.
Fails if anything published is for another processor.
#>
param(
    [Parameter(Mandatory)] [ValidateSet('framework', 'trimmed', 'aot', 'aot-framework')] [string[]] $Variants,
    [Parameter(Mandatory)] [string] $Destination,
    [ValidateSet('win-x64', 'win-arm64')] [string] $Runtime = 'win-x64',
    [string[]] $Extra = @()
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot
$options = @{
    'framework'     = '--self-contained', 'false', '-p:WindowsAppSDKSelfContained=false', '-p:PublishReadyToRun=true'
    'trimmed'       = '--self-contained', 'true', '-p:PublishTrimmed=true', '-p:PublishReadyToRun=true'
    'aot'           = '--self-contained', 'true', '-p:PublishAot=true'
    'aot-framework' = '--self-contained', 'true', '-p:PublishAot=true', '-p:WindowsAppSDKSelfContained=false'
}
$failed = @()
foreach ($variant in $Variants) {
    $folder = Join-Path $Destination $variant
    # Its own intermediate files: the variants would otherwise reuse each other's.
    $scratch = Join-Path $repository ".build/publish/$(Split-Path $Destination -Leaf)-$Runtime-$variant"
    "::group::Publish $variant for $Runtime"
    dotnet publish "$repository/src/Glassine.App" -c Release -r $Runtime -o $folder --artifacts-path $scratch @($options[$variant]) @Extra
    $code = $LASTEXITCODE
    '::endgroup::'
    if ($code) { "$variant FAILED"; $failed += $variant; continue }
    $files = @(Get-ChildItem $folder -Recurse -File | Where-Object Extension -ne '.pdb' | Sort-Object Length -Descending)
    $total = ($files | Measure-Object Length -Sum).Sum
    & "$PSScriptRoot/Test-Architecture.ps1" -Path @($files | Where-Object Extension -in '.dll', '.exe').FullName -Architecture $Runtime.Substring(4)
    '{0} for {1}: {2:N1} MB in {3} files, without symbols' -f $variant, $Runtime, ($total / 1MB), $files.Count
    $files | Select-Object -First 14 | ForEach-Object { '{0,14:N0}  {1}' -f $_.Length, [IO.Path]::GetRelativePath((Resolve-Path $folder), $_.FullName) }
}
if ($failed) { throw "Failed: $($failed -join ', ')" }
