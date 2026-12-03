param([switch]$Test)
$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/UnionMetadata'
$meta = Get-ChildItem $sdk -Filter Windows.winmd -Recurse | Where-Object DirectoryName -NotMatch 'Facade' | Sort-Object FullName -Descending | Select-Object -First 1
if (!$meta) { throw 'Install the Windows 10 or 11 SDK to build. The released EXE does not require the SDK.' }
New-Item -Force -ItemType Directory build | Out-Null
& "$framework/csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /out:build/MapleLedger.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Runtime.dll /r:System.Runtime.WindowsRuntime.dll /r:$($meta.FullName) Core.cs Stats.cs Capture.cs Tracking.cs App.cs
if ($LASTEXITCODE) { exit $LASTEXITCODE }
if ($Test) {
    $p = Start-Process -FilePath (Resolve-Path build/MapleLedger.exe) -ArgumentList '--self-test' -PassThru -Wait
    if ($p.ExitCode) { throw "Self-test failed ($($p.ExitCode))" }
    'Metric, capture and offline OCR checks passed.'
}

