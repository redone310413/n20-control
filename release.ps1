# Publishes a new version: .\release.ps1 1.2.0 "What changed"
# Everyone who has the app installed gets it automatically within a day.
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version, [string]$Notes = "N20 Control $Version")
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
function Invoke-Step([string]$What, [scriptblock]$Do) { Write-Host "> $What"; & $Do; if ($LASTEXITCODE) { throw "$What failed" } }

$proj = "$PSScriptRoot\src\QCYControl.csproj"
$text = [IO.File]::ReadAllText($proj) -replace '<Version>[^<]*</Version>', "<Version>$Version</Version>"
[IO.File]::WriteAllText($proj, $text)
Invoke-Step 'Build' { dotnet build src -c Release -o out -v q --nologo }
$exe = "$PSScriptRoot\out\N20Control.exe"
Write-Host '> Test (about half a minute)'
$t = Start-Process $exe "--selftest `"$PSScriptRoot\out`"" -PassThru -Wait
if ($t.ExitCode) { Get-Content out\selftest.txt | Select-String FAIL; throw 'Tests failed, nothing was published' }
(Get-FileHash $exe -Algorithm SHA256).Hash | Out-File "$exe.sha256" -Encoding ascii # the app checks its download against this
Invoke-Step 'Stage' { git add -A }
git diff --cached --quiet
if ($LASTEXITCODE) { Invoke-Step 'Commit' { git commit -q -m "Version $Version" } }
Invoke-Step 'Upload code' { git push -q origin HEAD }
Invoke-Step 'Publish' { gh release create "v$Version" $exe "$exe.sha256" --title "N20 Control $Version" --notes $Notes }
