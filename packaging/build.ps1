# 配るファイルを artifacts/release/<バージョン> に作る。どこにも送らない。手順は packaging/README.md
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$version = ([xml](Get-Content "$root\Directory.Build.props" -Raw -Encoding UTF8)).SelectSingleNode('//Version').InnerText
$out = "$root\artifacts\release\$version"
$editor = "$root\artifacts\editor"
$manifests = "$out\winget\manifests\d\Dolly\AUMapEditor\$version"

function Invoke-Tool {
    param([string]$Exe, [string[]]$Arguments)
    & $Exe @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Exe $($Arguments -join ' ') : $LASTEXITCODE" }
}

# プラグインのバージョンもそろえる
if ((Get-Content "$root\runtime\AUMapRuntime\Plugin.cs" -Raw -Encoding UTF8) -notmatch "`"AUMap Runtime`", `"$([regex]::Escape($version))`"") {
    throw "runtime/AUMapRuntime/Plugin.cs のバージョンが $version ではありません"
}

foreach ($dir in $out, $editor) { if (Test-Path $dir) { Remove-Item $dir -Recurse -Force -Confirm:$false } }
New-Item -ItemType Directory -Force $manifests | Out-Null

# コマンドのパッケージ
Invoke-Tool dotnet @('pack', "$root\AUMapSystem.slnx", '-c', 'Release', '-o', $out, '-v', 'q', '--nologo')

# エディタのインストーラー。.NET も入れて、ほかに何も要らないようにする
Invoke-Tool dotnet @('publish', "$root\src\AUMapSystem.Editor", '-c', 'Release', '--self-contained', 'true', '-o', $editor, '-v', 'q', '--nologo')
$dotnet = Split-Path (Get-Command dotnet).Source
Copy-Item "$dotnet\LICENSE.txt" "$editor\DOTNET-LICENSE.txt"
Copy-Item "$dotnet\ThirdPartyNotices.txt" "$editor\DOTNET-THIRD-PARTY-NOTICES.txt"
Invoke-Tool dotnet @('restore', "$PSScriptRoot\InnoSetup.csproj", '-v', 'q')
$inno = ([xml](Get-Content "$PSScriptRoot\InnoSetup.csproj" -Raw -Encoding UTF8)).SelectSingleNode('//PackageDownload').Version.Trim('[', ']')
$packages = (& dotnet nuget locals global-packages --list) -replace '^global-packages: ', ''
$iscc = Join-Path $packages "tools.innosetup\$inno\tools\ISCC.exe"
Invoke-Tool $iscc @('/Qp', "/DVersion=$version", "/DSource=$editor", "/DOutput=$out", "$PSScriptRoot\Editor.iss")

# winget のマニフェスト
$hash = (Get-FileHash "$out\AUMapEditor-$version-setup.exe" -Algorithm SHA256).Hash
$utf8 = New-Object System.Text.UTF8Encoding $false
foreach ($file in Get-ChildItem "$PSScriptRoot\winget\*.yaml") {
    $text = [IO.File]::ReadAllText($file.FullName).Replace('{version}', $version).Replace('{sha256}', $hash).Replace('{date}', (Get-Date -Format 'yyyy-MM-dd'))
    [IO.File]::WriteAllText("$manifests\$($file.Name)", $text, $utf8)
}
Invoke-Tool winget @('validate', '--manifest', $manifests)

Get-ChildItem $out -File | ForEach-Object { '{0,8:N1} MB  {1}' -f ($_.Length / 1MB), $_.Name }
