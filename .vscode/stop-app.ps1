# Stops only the MonitorWizard.exe built from this workspace, so the build can overwrite it.
$bin = Join-Path (Split-Path $PSScriptRoot -Parent) 'bin\'

Get-Process MonitorWizard -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($bin, [StringComparison]::OrdinalIgnoreCase) } |
    ForEach-Object {
        Stop-Process -InputObject $_ -Force -ErrorAction Stop
        $_.WaitForExit(5000) | Out-Null
    }
exit 0
