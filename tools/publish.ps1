#requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Tag,
    [switch]$NoRestore
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'HoYoGet.csproj'
if (!$Tag) { $Tag = 'v' + ([xml](Get-Content $project -Raw)).Project.PropertyGroup.Version }
if ($Tag -cnotmatch '^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$') {
    throw "无效的发布标签 $Tag"
}
$version = $Tag.Substring(1)
$dest = Join-Path $root "dist/$Tag"
# Never publish from an existing app directory. It may contain local account data.
$stage = Join-Path $root ("bin/packages/" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
if (!$NoRestore) {
    dotnet restore $project -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true
    if ($LASTEXITCODE) {throw '还原依赖失败'}
}
foreach ($runtime in 'framework-dependent','self-contained') {
    foreach ($layout in 'single','multi') {
        $single = $layout -eq 'single'
        $contained = $runtime -eq 'self-contained'
        $name = "HoYoGet-Next-windows-$version-win-x64-$runtime-$layout"
        $out = Join-Path $stage $name
        dotnet publish $project -c Release --no-restore -r win-x64 -o $out "-p:Version=$version" `
            "-p:SelfContained=$contained" "-p:PublishSingleFile=$single" -p:DebugType=None -p:DebugSymbols=false
        if ($LASTEXITCODE) { throw "发布失败 $name" }
        $exe = Get-Item (Join-Path $out 'HoYoGet.exe')
        if ($exe.VersionInfo.ProductVersion -cne $version) {throw "EXE 版本不匹配 $name"}
        if ($single) {
            if (@(Get-ChildItem -LiteralPath $out -Force).Count -ne 1) { throw "单文件发布存在额外依赖 $name" }
            Copy-Item -LiteralPath $exe.FullName -Destination (Join-Path $stage "$name.exe")
        } else {
            if ((Test-Path "$out/coreclr.dll") -ne $contained -or !(Test-Path "$out/assets/gt4/index.html")) {
                throw "运行库或 WebView2 资源异常 $name"
            }
            [IO.Compression.ZipFile]::CreateFromDirectory($out, (Join-Path $stage "$name.zip"))
        }
    }
}
New-Item -ItemType Directory -Path $dest -Force | Out-Null
Get-ChildItem -LiteralPath $stage -File | ForEach-Object {
    Copy-Item -LiteralPath $_.FullName -Destination $dest -Force
}
Get-ChildItem -LiteralPath $dest -File | Select-Object Name,Length
