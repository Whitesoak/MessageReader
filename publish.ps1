param([switch]$Create)
$ErrorActionPreference='Stop'
$repo='Whitesoak/MessageReader'
$gh=(Get-Command gh.exe -ErrorAction Stop).Source
function Invoke-CheckedCommand {
    param($Command)
    & $Command @args
    if ($LASTEXITCODE) { throw "$Command failed" }
}
Push-Location $PSScriptRoot
try {
    if ((Invoke-CheckedCommand git branch --show-current) -ne 'main' -or (Invoke-CheckedCommand git status --porcelain)) { throw 'Commit changes on main first.' }
    if ((Invoke-CheckedCommand git remote get-url --push origin) -ne "https://github.com/$repo.git") { throw 'Unexpected origin.' }
    if ((Invoke-CheckedCommand $gh api user --jq .login) -ne 'Whitesoak') { throw 'Sign in as Whitesoak first.' }
    $version=([xml](Get-Content Directory.Build.props -Raw)).Project.PropertyGroup.Version
    $commit=Invoke-CheckedCommand git rev-parse HEAD
    & .\build.ps1
    if ($Create) { Invoke-CheckedCommand $gh repo create $repo --public --description 'CAN log analysis for Windows: ASC, BLF and DBC' }
    $helper='credential.https://github.com.helper=!gh auth git-credential'
    Invoke-CheckedCommand git -c credential.helper= -c $helper push -u origin main
    Invoke-CheckedCommand $gh release create "v$version" "artifacts/MessageReader-$version-Setup.exe" "artifacts/MessageReader-$version-win-x64-portable.zip" "artifacts/MessageReader-$version-source.zip" artifacts/SHA256SUMS.txt --repo $repo --target $commit --title "MessageReader $version" --generate-notes
} finally { Pop-Location }
