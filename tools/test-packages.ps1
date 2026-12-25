#requires -Version 7.0
param([Parameter(Mandatory)][string]$Tag,[switch]$WebView)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$dist=Join-Path $root "dist/$Tag"
$stage=Join-Path $root ("bin/package-tests/" + [guid]::NewGuid().ToString('N'))
$files=@(Get-ChildItem -LiteralPath $dist -File | Where-Object Extension -in '.exe','.zip')
if ($files.Count -ne 4) { throw 'Expected four Windows packages' }
foreach ($file in $files) {
    $testDir=Join-Path $stage $file.BaseName
    New-Item -ItemType Directory -Force $testDir | Out-Null
    if ($file.Extension -eq '.zip') {
        [IO.Compression.ZipFile]::ExtractToDirectory($file.FullName,$testDir)
        $exe=Join-Path $testDir 'HoYoGet.exe'
    } else {
        $exe=Join-Path $testDir $file.Name
        Copy-Item -LiteralPath $file.FullName -Destination $exe
    }
    if(Test-Path (Join-Path $testDir 'data')){throw 'Package contains user data'}
    $arguments=@('--self-test','--expect-tag',$Tag)
    if($WebView){ $arguments+='--webview-test' }
    $log=Join-Path $testDir 'stderr.log'
    $proc=Start-Process -FilePath $exe -ArgumentList $arguments -WorkingDirectory $testDir -WindowStyle Hidden -PassThru -RedirectStandardError $log
    if (!$proc.WaitForExit(60000)) { $proc.Kill(); throw "Timed out: $file" }
    if ($proc.ExitCode -ne 0) {Get-Content $log; throw "Failed: $file ($($proc.ExitCode))"}
    Write-Host "Passed $($file.Name)"
}
