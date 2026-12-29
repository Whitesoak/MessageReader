param([switch]$SkipTests, [string]$DotnetPath)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$buildRoot = $PSScriptRoot
$packageVersion = ([xml](Get-Content -LiteralPath 'Directory.Build.props' -Raw)).Project.PropertyGroup.Version
# Keep a running portable release intact when building the next version.
$portableRoot = Join-Path $buildRoot "artifacts/portable-$packageVersion"
if (-not $DotnetPath) {
    if (Test-Path -LiteralPath '.tools\dotnet\dotnet.exe') { $DotnetPath = Join-Path $buildRoot '.tools\dotnet\dotnet.exe' }
    else { $DotnetPath = (Get-Command dotnet -ErrorAction Stop).Source }
}
# Keep SDK first-use files and package caches inside the workspace.
$env:DOTNET_CLI_HOME = Join-Path $buildRoot '.tools\cli-home'
$env:NUGET_PACKAGES = Join-Path $buildRoot '.tools\nuget'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:APPDATA = Join-Path $buildRoot '.tools\appdata'
$env:LOCALAPPDATA = Join-Path $buildRoot '.tools\localappdata'
New-Item -ItemType Directory -Force $env:APPDATA,$env:LOCALAPPDATA,(Join-Path $buildRoot '.tools\packages'),(Join-Path $buildRoot 'artifacts') | Out-Null
$config = Join-Path $buildRoot 'NuGet.Config'
if (Test-Path -LiteralPath '.tools\Offline.NuGet.Config') { $config = Join-Path $buildRoot '.tools\Offline.NuGet.Config' }
function Run-Dotnet([string[]]$Arguments) {
    & $DotnetPath @Arguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet failed ($LASTEXITCODE): $($Arguments -join ' ')" }
}
if (-not $SkipTests) {
    Run-Dotnet @('run','--project','tests/MessageReader.Tests/MessageReader.Tests.csproj','-c','Release',"-p:RestoreConfigFile=$config",'--',$buildRoot)
}
Run-Dotnet @('publish','src/MessageReader.App/MessageReader.App.csproj','-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=false','-p:DebugType=None',"-p:RestoreConfigFile=$config",'-o',$portableRoot,'--nologo')
if (-not $SkipTests) {
    $smokeBuildProcess = Start-Process -FilePath (Join-Path $portableRoot 'MessageReader.exe') -ArgumentList '--smoke' -WindowStyle Hidden -PassThru
    if (-not $smokeBuildProcess.WaitForExit(45000)) { $smokeBuildProcess.Kill(); throw 'WPF smoke test timed out' }
    $smokeText = Get-Content -LiteralPath (Join-Path $portableRoot 'smoke-result.txt') -Raw -Encoding UTF8
    if ($smokeBuildProcess.ExitCode -ne 0 -or $smokeText -notmatch 'extended-ui=passed' -or $smokeText -notmatch 'axis-cursors=passed' -or $smokeText -notmatch 'signal-filter=passed' -or $smokeText -notmatch 'range-select=passed' -or $smokeText -notmatch 'cursor-readout=passed') { throw "WPF smoke failed: $smokeText" }
    Write-Output $smokeText
    Copy-Item -LiteralPath $portableRoot/smoke-start.png -Destination artifacts/MessageReader-start.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-iris.png -Destination artifacts/MessageReader-iris.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-iris-layers.png -Destination artifacts/MessageReader-iris-layers.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-ui.png -Destination artifacts/MessageReader-preview.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-stacked.png -Destination artifacts/MessageReader-stacked-preview.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-layer-heights.png -Destination artifacts/MessageReader-layer-heights.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-window.png -Destination artifacts/MessageReader-window-preview.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-floating-export.png -Destination artifacts/MessageReader-multi-chart.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-measurement.png -Destination artifacts/MessageReader-measurement-preview.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-measurement-window.png -Destination artifacts/MessageReader-measurement-window.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-fine-time.png -Destination artifacts/MessageReader-fine-time.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-filter-applied.png -Destination artifacts/MessageReader-filter-preview.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-filter-panel.png -Destination artifacts/MessageReader-filter-panel.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-range-selection.png -Destination artifacts/MessageReader-range-selection.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-cursor-readouts.png -Destination artifacts/MessageReader-cursor-readouts.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-cursor-window.png -Destination artifacts/MessageReader-cursor-window.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-cursor-export.png -Destination artifacts/MessageReader-cursor-export.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-cursor-overlap.png -Destination artifacts/MessageReader-cursor-overlap.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-trace-merged.png -Destination artifacts/MessageReader-trace-merged.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-trace-long.png -Destination artifacts/MessageReader-trace-long.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-explorer.png -Destination artifacts/MessageReader-trace-explorer.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-detached.png -Destination artifacts/MessageReader-detached.png -Force
    Copy-Item -LiteralPath $portableRoot/smoke-dense-grid.png -Destination artifacts/MessageReader-dense-grid.png -Force
}
Copy-Item -LiteralPath README.md,THIRD-PARTY-NOTICES.md -Destination $portableRoot -Force
$runtimeNotices = @('LICENSE.TXT','THIRD-PARTY-NOTICES.TXT')
foreach ($notice in $runtimeNotices) {
    $noticeFile = Get-ChildItem -LiteralPath (Join-Path $env:NUGET_PACKAGES 'microsoft.netcore.app.runtime.win-x64') -Filter $notice -Recurse | Select-Object -First 1
    if ($noticeFile) { Copy-Item -LiteralPath $noticeFile.FullName -Destination (Join-Path $portableRoot ('DOTNET-' + $notice)) -Force }
    $desktopNotice = Get-ChildItem -LiteralPath (Join-Path $env:NUGET_PACKAGES 'microsoft.windowsdesktop.app.runtime.win-x64') -Filter $notice -Recurse | Select-Object -First 1
    if ($desktopNotice) { Copy-Item -LiteralPath $desktopNotice.FullName -Destination (Join-Path $portableRoot ('DOTNET-DESKTOP-' + $notice)) -Force }
}
# Hash only shipped files in this version's output.
$hashes = [ordered]@{}
Get-ChildItem -LiteralPath $portableRoot -File -Recurse | Where-Object { $_.Extension -ne '.pdb' -and $_.Name -ne 'checksums.json' -and $_.Name -notlike 'smoke-*' } | Sort-Object FullName | ForEach-Object {
    $relativePath = $_.FullName.Substring($portableRoot.Length + 1).Replace('\','/')
    $hashes[$relativePath] = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
}
[System.IO.File]::WriteAllText((Join-Path $portableRoot 'checksums.json'), ($hashes | ConvertTo-Json), (New-Object System.Text.UTF8Encoding($false)))
Add-Type -AssemblyName System.IO.Compression.FileSystem,System.IO.Compression
$payloadPath = Join-Path $buildRoot 'artifacts/payload.zip'
if (Test-Path -LiteralPath $payloadPath) { Remove-Item -LiteralPath $payloadPath }
$archive = [System.IO.Compression.ZipFile]::Open($payloadPath,[System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($relativePath in @($hashes.Keys) + @('checksums.json')) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $portableRoot $relativePath),$relativePath,[System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $archive.Dispose() }
Copy-Item -LiteralPath $payloadPath -Destination "artifacts/MessageReader-$packageVersion-win-x64-portable.zip" -Force
Run-Dotnet @('publish','src/MessageReader.Installer/MessageReader.Installer.csproj','-c','Release','-r','win-x64','--self-contained','true','-p:PublishSingleFile=true','-p:IncludeNativeLibrariesForSelfExtract=true','-p:EnableCompressionInSingleFile=true',"-p:RestoreConfigFile=$config",'-o','artifacts/setup','--nologo')
if (-not $SkipTests) {
    $env:DOTNET_BUNDLE_EXTRACT_BASE_DIR = Join-Path $buildRoot '.tools\bundle-extract'
    $setupSmokeLog = Join-Path $buildRoot 'artifacts\setup-smoke.txt'
    if (Test-Path -LiteralPath $setupSmokeLog) { Remove-Item -LiteralPath $setupSmokeLog }
    $setupSmokeProcess = Start-Process -FilePath (Join-Path $buildRoot 'artifacts\setup\MessageReader.Setup.exe') -ArgumentList @('--smoke', ('"' + $setupSmokeLog + '"')) -WindowStyle Hidden -PassThru
    if (-not $setupSmokeProcess.WaitForExit(30000)) { $setupSmokeProcess.Kill(); throw 'Installer UI smoke test timed out' }
    $setupSmokeText = Get-Content -LiteralPath $setupSmokeLog -Raw -Encoding UTF8
    if ($setupSmokeProcess.ExitCode -ne 0 -or $setupSmokeText -notmatch 'OK installer-ui icon=256') { throw "Installer UI smoke failed: $setupSmokeText" }
    Write-Output $setupSmokeText
}
$setupPackage = Join-Path $buildRoot "artifacts/MessageReader-$packageVersion-Setup.exe"
Copy-Item -LiteralPath artifacts/setup/MessageReader.Setup.exe -Destination $setupPackage -Force
$sourcePackage = Join-Path $buildRoot "artifacts/MessageReader-$packageVersion-source.zip"
if (Test-Path -LiteralPath $sourcePackage) { Remove-Item -LiteralPath $sourcePackage }
$sourceArchive = [System.IO.Compression.ZipFile]::Open($sourcePackage,[System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($sourceName in @('.gitignore','Directory.Build.props','NuGet.Config','MessageReader.slnx','build.ps1','publish.ps1','README.md','THIRD-PARTY-NOTICES.md')) {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($sourceArchive,(Join-Path $buildRoot $sourceName),$sourceName,[System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
    foreach ($sourceFolder in @('src','tests','samples','scripts')) {
        Get-ChildItem -LiteralPath (Join-Path $buildRoot $sourceFolder) -Recurse -File | Where-Object { $_.FullName -notmatch '\\(bin|obj|__pycache__)\\' } | ForEach-Object {
            $sourceRelative = $_.FullName.Substring($buildRoot.Length + 1).Replace('\','/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($sourceArchive,$_.FullName,$sourceRelative,[System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
} finally { $sourceArchive.Dispose() }
Get-FileHash -LiteralPath $setupPackage,$sourcePackage,"artifacts/MessageReader-$packageVersion-win-x64-portable.zip" -Algorithm SHA256 | ForEach-Object { $_.Hash + '  ' + [System.IO.Path]::GetFileName($_.Path) } | Set-Content -LiteralPath artifacts/SHA256SUMS.txt -Encoding ASCII
Write-Output "Ready: MessageReader $packageVersion installer, portable ZIP and source ZIP in artifacts/"
