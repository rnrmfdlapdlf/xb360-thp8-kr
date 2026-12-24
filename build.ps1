param([switch]$Assets,[switch]$Options,[string]$Python='python')
# 패처 빌드. -Assets: 원본 추출본과 패치 결과 XEX 트리로 차분·매니페스트를 다시 만든다.
$ErrorActionPreference='Stop'
$project=$PSScriptRoot
$root=Split-Path -Parent $project
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$xboxAssets=Join-Path $project 'Assets\Xbox360'
if($Assets){
  & $Python -I (Join-Path $root 'scripts\make_assets.py') (Join-Path $root 'extract') (Join-Path $root 'work\out\TH8_KO_v22_XEX') $project (Join-Path $xboxAssets 'tools\xdelta3.exe') ('v'+(Get-Date -Format 'yyMMdd'))
  if($LASTEXITCODE -ne 0){throw 'asset generation failed'}
}
# 선택 패치(치트 옵션) 차분. 한글 패치 차분은 그대로 두고 이것만 다시 만들 수 있다: -Options
if($Assets -or $Options){
  & $Python (Join-Path $root 'scripts\make_option_assets.py') (Join-Path $root 'extract') $project (Join-Path $xboxAssets 'tools\xdelta3.exe') (Join-Path $root 'work\out\TH8_KO_v22_XEX') (Join-Path $root 'work\out\TH8_KO_v22_CHEATS_XEX')
  if($LASTEXITCODE -ne 0){throw 'option asset generation failed'}
}
$manifest=Join-Path $xboxAssets 'manifest.json'
if(!(Test-Path -LiteralPath $manifest)){throw 'Assets\Xbox360\manifest.json is missing. Run build.ps1 -Assets.'}
$hash=(Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash.ToLowerInvariant()
$version='v'+(Get-Date -Format 'yyMMdd')
$utf8=New-Object System.Text.UTF8Encoding($false)
$gen=Join-Path $project 'src\Generated'
New-Item -ItemType Directory -Path $gen -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $gen 'BuildInfo.cs'),('namespace THP8KoreanPatcher { internal static class BuildInfo { internal const string Version = "'+$version+'"; } internal static class XboxBuildInfo { internal const string ManifestHash = "'+$hash+'"; } }'),$utf8)

$release=Join-Path $project 'bin\Release'
# 예전 자산으로 테스트하지 않도록 bin\Release 안을 비운다. 폴더 자체는 지우지 않는다(탐색기에서 열어 둔 경우 등).
# 사용방법.txt는 소스에 두지 않고 bin\Release에만 둔다(imas와 같음): 지우지 않고 그대로 둔다.
$full=[IO.Path]::GetFullPath($release)
if(-not $full.StartsWith([IO.Path]::GetFullPath($project))){throw 'unexpected release path'}
New-Item -ItemType Directory -Path $release -Force | Out-Null
Get-ChildItem -LiteralPath $release -Force | Where-Object Name -ne '사용방법.txt' | Remove-Item -Recurse -Force
if(!(Test-Path -LiteralPath (Join-Path $release '사용방법.txt'))){throw 'bin\Release\사용방법.txt is missing'}

# 검증된 도구만 넣는다. 패처는 실행 전에 도구 해시를 검사하지 않는다.
$tools=(Get-Content -LiteralPath $manifest -Raw | ConvertFrom-Json).tools
$verified=[ordered]@{
  'Xbox360\tools\exiso.exe'=($tools | Where-Object path -eq 'tools/exiso.exe').sha256
  'Xbox360\tools\xdelta3.exe'=($tools | Where-Object path -eq 'tools/xdelta3.exe').sha256
  'Tools\iso2god.exe'='1459fcf8ff5a89e039b02c68c06b006b7a036f3b1ca237c2d7e03d61bd211d47'
  'Tools\xextool.exe'='d93c1b814ad6ff124834f4235bf8aac9f09dba8d69c335ebecc8d6efe8d5a062'
}
foreach($rel in $verified.Keys){
  $src=Join-Path (Join-Path $project 'Assets') $rel
  if((Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash.ToLowerInvariant() -ne $verified[$rel]){throw "tool is not the verified build: $rel"}
}
Copy-Item -LiteralPath (Join-Path $project 'Assets') -Destination (Join-Path $release 'Assets') -Recurse
$xexVersion=(& (Join-Path $release 'Assets\Tools\xextool.exe') 2>&1 | Out-String)
if($xexVersion -notmatch 'XexTool v6\.3'){throw 'bundled xextool is not v6.3'}
New-Item -ItemType Directory -Path (Join-Path $release 'docs') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $project 'docs\LICENSE.txt'),(Join-Path $project 'docs\THIRD_PARTY_NOTICES.txt'),(Join-Path $project 'docs\xdelta-LICENSE.txt') -Destination (Join-Path $release 'docs')

$files=@(Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' -File | ForEach-Object FullName)+@(Get-ChildItem -LiteralPath $gen -Filter '*.cs' -File | ForEach-Object FullName)
$resources=@(Get-ChildItem -LiteralPath (Join-Path $project 'src\Resources') -Filter *.png | Sort-Object Name | ForEach-Object { '/resource:'+$_.FullName+',THP8KoreanPatcher.'+$_.Name })
$refs=@('/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Web.Extensions.dll')
& $compiler /nologo /target:winexe /platform:x64 /optimize+ ('/out:'+(Join-Path $release 'THP8KoreanPatcher.exe')) ('/win32manifest:'+(Join-Path $project 'src\app.manifest')) $resources $refs $files
if($LASTEXITCODE -ne 0){throw 'patcher compilation failed'}
# 확인용 콘솔판(배포하지 않음): obj\THP8KoreanPatcher.Console.exe --patch <원본> iso,god,xex
$obj=Join-Path $project 'obj'; New-Item -ItemType Directory -Path $obj -Force | Out-Null
& $compiler /nologo /target:exe /platform:x64 /optimize+ ('/out:'+(Join-Path $obj 'THP8KoreanPatcher.Console.exe')) $resources $refs $files
if($LASTEXITCODE -ne 0){throw 'console build failed'}
Set-Content -LiteralPath (Join-Path $release 'THP8KoreanPatcher.exe.config') -Encoding UTF8 -Value '<?xml version="1.0" encoding="utf-8"?><configuration><startup><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.8"/></startup><runtime><AppContextSwitchOverrides value="Switch.System.IO.UseLegacyPathHandling=false;Switch.System.IO.BlockLongPaths=false"/></runtime></configuration>'
# 배포 압축 파일: bin\Release-yyMMdd.zip (bin\Release 안의 내용이 zip의 맨 위에 온다)
$zip=Join-Path $project ('bin\Release-'+(Get-Date -Format 'yyMMdd')+'.zip')
if(Test-Path -LiteralPath $zip){Remove-Item -LiteralPath $zip -Force}
Compress-Archive -Path (Join-Path $release '*') -DestinationPath $zip
Write-Host "built $version manifest $hash"
Write-Host "zip $zip"
