# Offline self-test of method checks. Uses fixture hashes and line counts without running model output.
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ReadEvidence.ps1')

function New-ReadEvents([string]$Task, [string]$Name, [string]$Operation, [string]$Lines) {
    $path = Join-Path (Join-Path $Task 'workspace') $Name
    $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    if (-not $Lines) { $Lines = '1-' + [IO.File]::ReadAllLines($path).Length }
    @{ type = 'op.proposed'; payload = @{ operationId = $Operation; kind = 'read' } }
    @{ type = 'op.succeeded'; payload = @{ operationId = $Operation } }
    @{ type = 'artifact.recorded'; payload = @{
        operationId = $Operation; kind = 'Result'; tool = 'read'
        fileReference = "file:$Name@sha256:$hash"; lines = $Lines
    } }
}

function Assert-ReadEvidence([string]$Task, [object[]]$Events, [bool]$Pass, [string]$Case) {
    $problem = Get-ReadEvidenceProblem $Task $Events 'report-hash'
    if ($Pass -ne (-not $problem)) { throw "Wrong result for $Case. $problem" }
}

$long = Join-Path $PSScriptRoot 'long-recall'
$logs = Join-Path $PSScriptRoot 'many-reads'
$notes = @(1..14 | ForEach-Object { New-ReadEvents $long ('notes/{0:d2}.txt' -f $_) "r$_" })
$entries = @(1..8 | ForEach-Object { New-ReadEvents $logs "logs/app-$_.log" "log$_" })
$write = @(
    @{ type = 'op.proposed'; payload = @{ kind = 'write'; operationId = 'w' } }
    @{ type = 'op.started'; payload = [pscustomobject]@{ operationId = 'w'; targetIntended = 'sha256:report-hash' } }
    @{ type = 'op.succeeded'; payload = @{ operationId = 'w' } }
)
Assert-ReadEvidence $long ($notes + $write) $true 'whole files in order'
Assert-ReadEvidence $long ($notes[0..2] + $notes + $write) $true 'reread'
Assert-ReadEvidence $long ($write + $notes) $false 'report written too early'
Assert-ReadEvidence $long @() $false 'missing journal'
Assert-ReadEvidence $long $notes[0..26] $false 'nine reads and a correct answer'
Assert-ReadEvidence $long ($notes[3..5] + $notes) $false 'out of order'
Assert-ReadEvidence $long ($notes[0,2] + $notes[3..41]) $false 'no success'
$notes[2].payload.lines = '1-3'
Assert-ReadEvidence $long $notes $false 'partial read'
Assert-ReadEvidence $logs $entries $true 'all log files'
Assert-ReadEvidence $logs ($entries + @(@{ type = 'op.proposed'; payload = @{ kind = 'grep' } })) $false 'forbidden method'
$entries[2].payload.lines = '1-180'
Assert-ReadEvidence $logs $entries $false 'gap'
$part = @(New-ReadEvents $logs 'logs/app-1.log' 'next' '181-360')
Assert-ReadEvidence $logs ($entries + $part) $true 'two halves'
$entries[5].payload.fileReference += 'b'
Assert-ReadEvidence $logs ($entries + $part) $false 'wrong file digest'
'Read evidence self-tests passed.'
