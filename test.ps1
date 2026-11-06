$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
& .\build.ps1
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('unbusters-test-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $testRoot | Out-Null
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Copy-Item -LiteralPath dist\PhoneUnbusters.exe -Destination $testRoot
& $compiler /nologo /codepage:65001 "/out:$testRoot\Smoke.exe" /r:dist\PhoneUnbusters.exe /r:System.Windows.Forms.dll tests\Smoke.cs
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
& "$testRoot\Smoke.exe" $testRoot
if ($LASTEXITCODE -ne 0) { throw 'Smoke tests failed.' }

