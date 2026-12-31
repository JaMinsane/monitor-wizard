# Creates the installer and the portable ZIP in artifacts\release.
# Needs Inno Setup 6: winget install JRSoftware.InnoSetup
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot
$app = Join-Path $root 'artifacts\Monitor Wizard'
$release = Join-Path $root 'artifacts\release'

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 not found. Run: winget install JRSoftware.InnoSetup' }

$version = ([xml](Get-Content "$root\MonitorWizard.csproj")).SelectSingleNode('//Version').InnerText

# Start clean so files from an older build are never shipped.
foreach ($folder in $app, $release) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
}
New-Item -ItemType Directory $release | Out-Null

# Includes .NET and the Windows App SDK, so users need nothing else.
# Not trimmed: trimming can remove code that is only found at run time.
dotnet publish "$root\MonitorWizard.csproj" -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -p:WindowsPackageType=None -p:WindowsAppSDKSelfContained=true `
    -p:PublishTrimmed=false -p:DebugType=None `
    --artifacts-path "$root\artifacts\build" -o $app
if ($LASTEXITCODE -ne 0) { throw 'The app could not be built.' }
Copy-Item "$root\LICENSE" "$app\LICENSE.txt"

& $iscc /Qp "/DAppVersion=$version" "$PSScriptRoot\MonitorWizard.iss"
if ($LASTEXITCODE -ne 0) { throw 'The installer could not be created.' }

Compress-Archive $app "$release\MonitorWizard-$version-portable.zip"

Get-ChildItem $release | ForEach-Object { '{0}  {1:N0} MB' -f $_.FullName, ($_.Length / 1MB) }
