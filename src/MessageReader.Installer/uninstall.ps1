# Removes only files recorded by the per-user installer. User-added files are preserved.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$installRoot = [System.IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
$installMarker = Join-Path $installRoot '.message-reader-install.json'
if (-not (Test-Path -LiteralPath $installMarker)) { throw 'MessageReader install marker is missing.' }
$installData = Get-Content -LiteralPath $installMarker -Raw -Encoding UTF8 | ConvertFrom-Json
if ($installData.Product -ne 'MessageReader' -or $installRoot -eq [System.IO.Path]::GetPathRoot($installRoot).TrimEnd('\')) { throw 'Invalid install location.' }
if ([System.Windows.MessageBox]::Show('确定卸载 MessageReader？自行添加的文件将保留。','MessageReader','YesNo','Question') -ne 'Yes') { exit }
if (Get-Process -Name MessageReader -ErrorAction SilentlyContinue) { [System.Windows.MessageBox]::Show('请先关闭 MessageReader，然后重新卸载。','MessageReader'); exit 1 }
foreach ($relativeFile in $installData.Files) {
    $deleteTarget = [System.IO.Path]::GetFullPath((Join-Path $installRoot $relativeFile))
    if (-not $deleteTarget.StartsWith($installRoot + '\',[System.StringComparison]::OrdinalIgnoreCase)) { throw 'Invalid manifest path.' }
    if (Test-Path -LiteralPath $deleteTarget -PathType Leaf) { Remove-Item -LiteralPath $deleteTarget -Force }
}
foreach ($shortcut in $installData.Shortcuts) {
    $allowedLinks = @((Join-Path ([Environment]::GetFolderPath('Programs')) 'MessageReader.lnk'), (Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'MessageReader.lnk'))
    if ($allowedLinks -contains $shortcut -and (Test-Path -LiteralPath $shortcut)) { Remove-Item -LiteralPath $shortcut -Force }
}
Remove-Item -LiteralPath 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\MessageReader' -ErrorAction SilentlyContinue
# Remove empty directories only; there is no recursive file deletion.
Get-ChildItem -LiteralPath $installRoot -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
    if ($_.FullName.StartsWith($installRoot + '\',[System.StringComparison]::OrdinalIgnoreCase) -and -not (Get-ChildItem -LiteralPath $_.FullName -Force)) { Remove-Item -LiteralPath $_.FullName }
}
if (-not (Get-ChildItem -LiteralPath $installRoot -Force)) { Remove-Item -LiteralPath $installRoot }
[System.Windows.MessageBox]::Show('MessageReader 已卸载。','MessageReader') | Out-Null
