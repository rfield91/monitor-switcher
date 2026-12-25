#Requires -Version 7
<#
Switches between the work (desk) and sim (triple) monitor layouts.

  No arguments     show the menu
  -Layout Work     switch straight away, no menu (also: Sim)
  -DryRun          show what would happen without changing anything
#>
param(
    [ValidateSet('Work', 'Sim')] [string] $Layout,
    [switch] $DryRun
)

$ErrorActionPreference = 'Stop'

# Monitors are matched by model + graphics card port rather than DisplayId, because
# DisplayIds renumber when a monitor isn't detected. If you move a cable to another
# port, run Get-DisplayInfo and copy the new values out of DevicePath.
$Monitors = @{
    DeskLG4K   = 'GSM5B09#*UID512#'     # DisplayId 1, LG Ultra HD
    DeskLGWide = 'GSM7756#*UID4357#'    # DisplayId 4, LG HDR WQHD
    SimA       = 'SAM7489#*UID4353#'    # DisplayId 2, Odyssey G5
    SimB       = 'SAM7489#*UID4355#'    # DisplayId 3, Odyssey G5
    SimC       = 'SAM748A#*UID4352#'    # DisplayId 5, Odyssey G5 (HDMI)
}

$Layouts = @{
    Work = @{ On = 'DeskLG4K', 'DeskLGWide';   Primary = 'DeskLGWide' }
    Sim  = @{ On = 'SimA', 'SimB', 'SimC';     Primary = 'SimA' }
}

function Get-Monitors {
    # Returns name -> display info for every configured monitor Windows can see.
    $found = @{}
    $displays = @(Get-DisplayInfo)
    foreach ($name in $Monitors.Keys) {
        $match = $displays | Where-Object DevicePath -Like "*$($Monitors[$name])*"
        if ($match) { $found[$name] = $match }
    }
    $found
}

function Get-CurrentLayout {
    $found = Get-Monitors
    $active = @($found.Keys | Where-Object { $found[$_].Active } | Sort-Object)
    foreach ($name in $Layouts.Keys) {
        if (($active -join ',') -eq (($Layouts[$name].On | Sort-Object) -join ',')) { return $name }
    }
    'Mixed'
}

function Wait-Until([scriptblock] $Condition, [int] $Seconds = 8) {
    # Monitors take a few seconds to wake, so poll instead of trusting a fixed delay.
    $deadline = (Get-Date).AddSeconds($Seconds)
    do {
        if (& $Condition) { return $true }
        Start-Sleep -Milliseconds 500
    } while ((Get-Date) -lt $deadline)
    $false
}

function Invoke-Step([string] $Text, [scriptblock] $Action, [scriptblock] $Check) {
    Write-Host "  $Text... " -NoNewline
    try {
        & $Action
        if (Wait-Until $Check) { Write-Host 'ok' -ForegroundColor Green }
        else { Write-Host 'no effect' -ForegroundColor Yellow }
    }
    catch { Write-Host "failed: $($_.Exception.Message)" -ForegroundColor Yellow }
}

function Test-Layout([string] $Name) {
    $now = Get-Monitors
    $primary = $now[$Layouts[$Name].Primary]
    (Get-CurrentLayout) -eq $Name -and $primary -and $primary.Primary
}

function Switch-Layout([string] $Name) {
    $want = $Layouts[$Name]
    $found = Get-Monitors

    $missing = @($want.On | Where-Object { -not $found.ContainsKey($_) })
    if ($missing) {
        throw "Windows can't see: $($missing -join ', '). Check power and cables. Nothing was changed."
    }

    if ($DryRun) {
        $on = @($want.On | Where-Object { -not $found[$_].Active })
        $off = @($found.Keys | Where-Object { $_ -notin $want.On -and $found[$_].Active } | Sort-Object)
        Write-Host "[dry run] $Name - enable: $($on -join ', ') | primary: $($want.Primary) | disable: $($off -join ', ')"
        return
    }

    Write-Host "Switching to $Name layout..."

    # One monitor at a time: enable, set primary, then disable the rest. Doing it all in a
    # single Enable-Display -DisplayIdToDisable call left a mix of both layouts.
    # Each pass only does what's still needed, so a retry picks up where the last one stopped.
    foreach ($pass in 1..3) {
        if ($pass -gt 1) { Write-Host "Not there yet, trying again ($pass of 3)..." }

        foreach ($m in $want.On) {
            $now = Get-Monitors
            if ($now[$m] -and -not $now[$m].Active) {
                Invoke-Step "Turning on $m" { Enable-Display -DisplayId $now[$m].DisplayId } { (Get-Monitors)[$m].Active }
            }
        }

        $m = $want.Primary
        $now = Get-Monitors
        if ($now[$m].Active -and -not $now[$m].Primary) {
            Invoke-Step "Making $m primary" { Set-DisplayPrimary -DisplayId $now[$m].DisplayId } { (Get-Monitors)[$m].Primary }
        }

        # Only turn the other layout off once this one's primary is up, so a screen always stays on.
        if ((Get-Monitors)[$want.Primary].Primary) {
            foreach ($m in @($Monitors.Keys | Where-Object { $_ -notin $want.On } | Sort-Object)) {
                $now = Get-Monitors
                if ($now[$m].Active) {
                    Invoke-Step "Turning off $m" { Disable-Display -DisplayId $now[$m].DisplayId } { -not (Get-Monitors)[$m].Active }
                }
            }
        }

        if (Test-Layout $Name) {
            # Enable/Disable-Display don't save the layout, but Set-DisplayPrimary does. Then
            # check again, in case Windows changed something as the monitors settled.
            Set-DisplayPrimary -DisplayId (Get-Monitors)[$want.Primary].DisplayId
            Start-Sleep -Seconds 3
            if (Test-Layout $Name) {
                Write-Host 'Done.' -ForegroundColor Green
                return
            }
        }
    }

    $state = Get-Monitors
    $lines = foreach ($m in $Monitors.Keys | Sort-Object) {
        $text = if (-not $state[$m]) { 'not detected' } elseif ($state[$m].Primary) { 'on, primary' } elseif ($state[$m].Active) { 'on' } else { 'off' }
        "  ${m}: $text"
    }
    throw "Couldn't finish switching to $Name. Monitors are now:`n$($lines -join "`n")"
}

try {
    Import-Module DisplayConfig

    if (-not $Layout) {
        Write-Host ''
        Write-Host '  Monitor layout' -ForegroundColor Cyan
        Write-Host "  Current: $(Get-CurrentLayout)"
        Write-Host ''
        Write-Host '  [W] Work - 2 desk monitors'
        Write-Host '  [S] Sim  - triple monitors'
        Write-Host '  [Q] Quit'
        Write-Host ''
        choice.exe /c WSQ /n /m '  Press a key:'
        switch ($LASTEXITCODE) {
            1 { $Layout = 'Work' }
            2 { $Layout = 'Sim' }
            default { exit 0 }
        }
    }

    Switch-Layout $Layout
    Start-Sleep -Seconds 1
}
catch {
    Write-Host "`n$($_.Exception.Message)" -ForegroundColor Red
    # Keep the window open so the error can be read.
    Read-Host 'Press Enter to close' | Out-Null
    exit 1
}
