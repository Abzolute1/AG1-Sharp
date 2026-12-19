# These prompts require a particular method as well as a correct answer. Only count the Host's own
# successful read receipts. A model's requested calls and its final description cannot prove execution.
function Get-ReadEvidenceProblem([string]$TaskFolder, [object[]]$Events, [string]$ReportHash) {
    $ErrorActionPreference = 'Stop'
    $taskName = Split-Path -Leaf $TaskFolder
    if ($taskName -notin 'long-recall', 'many-reads') { return }
    $ordered = $taskName -eq 'long-recall'
    $files = if ($ordered) {
        1..14 | ForEach-Object { 'notes/{0:d2}.txt' -f $_ }
    } else {
        1..8 | ForEach-Object { "logs/app-$_.log" }
    }
    $expected = @{}
    foreach ($name in $files) {
        $path = Join-Path (Join-Path $TaskFolder 'workspace') $name
        $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
        $expected["file:$name@sha256:$hash"] = [pscustomobject]@{
            Name = $name
            Lines = [IO.File]::ReadAllLines($path).Length
        }
    }

    $actions = @{}
    $reportWrites = @{}
    $successful = @{}
    $covered = @{}
    $seen = @{}
    foreach ($entry in $Events) {
        if ($entry.type -eq 'op.proposed') {
            $kind = $entry.payload.kind
            if (-not $ordered -and $kind -in 'grep', 'find', 'shell') {
                return "Used $kind despite the requested read-only method."
            }
            $actions[$entry.payload.operationId] = $kind
        } elseif ($entry.type -eq 'op.started' -and $ReportHash -and $actions[$entry.payload.operationId] -eq 'write') {
            if ($entry.payload.PSObject.Properties['targetIntended'] -and $entry.payload.targetIntended -eq "sha256:$ReportHash") {
                $reportWrites[$entry.payload.operationId] = $true
            }
        } elseif ($entry.type -eq 'op.succeeded') {
            $id = $entry.payload.operationId
            if ($actions[$id] -eq 'read') { $successful[$id] = $true }
            if ($ordered -and $reportWrites[$id] -and $seen.Count -ne $files.Count) {
                return "Wrote the report after only $($seen.Count) of $($files.Count) required full reads."
            }
        } elseif ($entry.type -eq 'artifact.recorded' -and $entry.payload.tool -eq 'read' -and $entry.payload.kind -eq 'Result') {
            $result = $entry.payload
            if (-not $successful[$result.operationId] -or -not $result.fileReference) { continue }
            $item = $expected[$result.fileReference.Replace('\', '/')]
            if (-not $item -or $seen[$item.Name]) { continue }
            $successful.Remove($result.operationId)
            # Only long-recall requires a whole file per call. For logs, combine recorded line ranges.
            if ($ordered) {
                if ($result.lines -ne "1-$($item.Lines)") { continue }
            } else {
                if ($result.lines -notmatch '^(\d+)-(\d+)$') { continue }
                $first = [int]$Matches[1]
                $last = [int]$Matches[2]
                if ($first -lt 1 -or $last -gt $item.Lines -or $last -lt $first) { continue }
                if (-not $covered.ContainsKey($item.Name)) { $covered[$item.Name] = @{} }
                for ($i = $first; $i -le $last; $i++) { $covered[$item.Name][$i] = $true }
                if ($covered[$item.Name].Count -ne $item.Lines) { continue }
            }
            if ($ordered -and $item.Name -ne $files[$seen.Count]) {
                return "Read $($item.Name) before $($files[$seen.Count])."
            }
            $seen[$item.Name] = $true
        }
    }
    if ($seen.Count -ne $files.Count) {
        $missing = @($files | Where-Object { -not $seen[$_] })
        return "Missing verified reads of $($missing -join ', ')."
    }
}
