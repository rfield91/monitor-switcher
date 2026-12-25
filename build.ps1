<#
Builds dist\MonitorSwitcher.exe with the C# compiler that ships in Windows, so there is
nothing to install. That compiler only understands C# 5 (no $"" strings, no ?. operator).

  -Test           also build and run the self-test, which never changes your monitors
  -SkipHardware   leave out the self-test checks that need real monitors (for build servers)
  -Version        version number to put in the .exe; releases set this from the git tag
  -OutDir         where to put the .exe, if not dist
#>
param(
    [switch] $Test,
    [switch] $SkipHardware,
    [ValidatePattern('^\d+\.\d+\.\d+$')] [string] $Version = '0.0.0',
    [string] $OutDir = (Join-Path $PSScriptRoot 'dist')
)

$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = Join-Path $PSScriptRoot 'src'
$dist = (New-Item -ItemType Directory -Force $OutDir).FullName

$common = @('/nologo', '/optimize+', '/warn:4', '/warnaserror+', '/platform:anycpu', '/utf8output', '/codepage:65001',
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll',
    '/r:System.Runtime.Serialization.dll', '/r:System.Xml.dll')

$versionFile = Join-Path ([IO.Path]::GetTempPath()) "MonitorSwitcher.Version.$PID.cs"
Set-Content $versionFile "[assembly: System.Reflection.AssemblyVersion(`"$Version.0`")]"
try {
    & $csc @common /target:winexe "/out:$dist\MonitorSwitcher.exe" "/win32icon:$src\app.ico" "/win32manifest:$src\app.manifest" `
        "/resource:$src\app.ico,app.ico" "$src\*.cs" $versionFile
}
finally { Remove-Item $versionFile -ErrorAction SilentlyContinue }
if ($LASTEXITCODE) { throw 'Build failed. If the file is in use, exit Monitor Switcher from the tray first.' }
Get-Item "$dist\MonitorSwitcher.exe" | ForEach-Object { "Built $($_.FullName) $Version ($([math]::Round($_.Length / 1KB)) KB)" }

if ($Test) {
    $exe = Join-Path ([IO.Path]::GetTempPath()) "MonitorSwitcher.SelfTest.$PID.exe"
    $files = 'DisplayApi', 'DisplayManager', 'Settings', 'ActivityMonitor' | ForEach-Object { "$src\$_.cs" }
    & $csc @common /nowarn:649 /target:exe "/out:$exe" @files "$PSScriptRoot\tests\SelfTest.cs"
    if ($LASTEXITCODE) { throw 'Self-test build failed.' }
    $testArgs = if ($SkipHardware) { '--skip-hardware' }
    try { & $exe $testArgs; if ($LASTEXITCODE) { throw 'Self-test failed.' } }
    finally { Remove-Item $exe -ErrorAction SilentlyContinue }
}
