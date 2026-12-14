#Requires -Version 7.0
# PowerShell 7 only: the report uses [IO.Path]::GetRelativePath, which Windows PowerShell 5.1's .NET does not have.
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$Workspace,

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string[]]$Artifact
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# A lightweight, deterministic delivery preflight for supervised web/artifact runs. It is intentionally not a browser
# test: it proves that declared roots exist and that their local HTML/CSS/ES-module dependency graph resolves inside the
# workspace. A model may not treat a passing report as evidence of gameplay, visual quality, or network availability.
# The roots are the supervised runner's own (build\DevWorkspaceRoots.psd1), so the two never disagree on where a dev
# workspace may be; the reference containment below is to the root the workspace is under.
$workspaceRoots = @((Import-PowerShellDataFile -LiteralPath (Join-Path $PSScriptRoot 'DevWorkspaceRoots.psd1')).Roots)
$resolvedWorkspace = [IO.Path]::GetFullPath($Workspace)
$resolvedRoot = $null
foreach ($candidate in $workspaceRoots) {
    $root = [IO.Path]::GetFullPath($candidate).TrimEnd('\') + '\'
    if ($resolvedWorkspace.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
        $resolvedRoot = $root
        break
    }
}
if ($null -eq $resolvedRoot) {
    throw "The artifact preflight only reads workspaces below one of: $($workspaceRoots -join ', ')"
}
if (-not (Test-Path -LiteralPath $resolvedWorkspace -PathType Container)) {
    throw "Workspace does not exist: $resolvedWorkspace"
}

function Resolve-WorkspacePath([string]$Relative, [string]$FromDirectory) {
    if ([string]::IsNullOrWhiteSpace($Relative) -or [IO.Path]::IsPathRooted($Relative)) { return $null }
    $candidate = [IO.Path]::GetFullPath((Join-Path $FromDirectory $Relative))
    if (-not $candidate.StartsWith($resolvedRoot, [StringComparison]::OrdinalIgnoreCase)) { return $null }
    return $candidate
}

function Resolve-LocalReference([string]$Reference, [string]$FromFile) {
    $clean = ($Reference -replace '[?#].*$', '').Trim()
    if ([string]::IsNullOrWhiteSpace($clean) -or $clean.StartsWith('#') -or $clean -match '^(?i:https?:|data:|mailto:|tel:|//)') { return $null }
    # ES-module bare specifiers (for example `three`) are resolved by an import map or a bundler. They are not local
    # paths, so this file-only preflight deliberately leaves their resolution to the declared runtime rather than
    # falsely reporting every package import as a missing workspace file.
    $isRootRelative = $clean.StartsWith('/')
    $fromExtension = [IO.Path]::GetExtension($FromFile).ToLowerInvariant()
    # HTML and CSS URLs are paths unless they name a scheme. JavaScript is different: a bare specifier is a package
    # name (or an import-map key), so only explicit relative/root-relative module imports belong to this file graph.
    if ($fromExtension -in '.js', '.mjs' -and -not $isRootRelative -and -not $clean.StartsWith('./') -and -not $clean.StartsWith('../')) { return $null }
    $base = if ($isRootRelative) { $resolvedWorkspace } else { Split-Path -Parent $FromFile }
    $relative = if ($isRootRelative) { $clean.TrimStart('/') } else { $clean }
    $first = Resolve-WorkspacePath $relative $base
    if ($null -eq $first) { return [pscustomobject]@{ Reference = $Reference; Resolved = $null } }
    $candidates = @($first)
    if ([string]::IsNullOrWhiteSpace([IO.Path]::GetExtension($first))) {
        $candidates += "$first.js", "$first.mjs", (Join-Path $first 'index.js')
    }
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return [pscustomobject]@{ Reference = $Reference; Resolved = $candidate }
        }
    }
    return [pscustomobject]@{ Reference = $Reference; Resolved = $null }
}

function Get-LocalReferences([string]$File) {
    $content = Get-Content -LiteralPath $File -Raw
    $extension = [IO.Path]::GetExtension($File).ToLowerInvariant()
    $patterns = switch ($extension) {
        '.html' { @('(?is)<(?:script|link)\b[^>]*(?:src|href)\s*=\s*["''](?<path>[^"'']+)["'']') }
        '.htm' { @('(?is)<(?:script|link)\b[^>]*(?:src|href)\s*=\s*["''](?<path>[^"'']+)["'']') }
        '.js' { @('(?m)^\s*(?:import|export)\s+(?:[^;\r\n]*?\s+from\s+)?["''](?<path>[^"'']+)["'']') }
        '.mjs' { @('(?m)^\s*(?:import|export)\s+(?:[^;\r\n]*?\s+from\s+)?["''](?<path>[^"'']+)["'']') }
        '.css' { @('(?im)@import\s+(?:url\()?\s*["'']?(?<path>[^"''\)\s;]+)') }
        default { @() }
    }
    foreach ($pattern in $patterns) {
        foreach ($match in [regex]::Matches($content, $pattern)) {
            $path = $match.Groups['path'].Value
            if (-not [string]::IsNullOrWhiteSpace($path)) { $path }
        }
    }
}

$queue = [System.Collections.Generic.Queue[string]]::new()
$seen = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$missingRoots = [System.Collections.Generic.List[string]]::new()
$unresolved = [System.Collections.Generic.List[object]]::new()
foreach ($item in $Artifact) {
    $root = Resolve-WorkspacePath $item $resolvedWorkspace
    if ($null -eq $root -or -not (Test-Path -LiteralPath $root -PathType Leaf)) {
        $missingRoots.Add($item)
        continue
    }
    $queue.Enqueue($root)
}

while ($queue.Count -gt 0) {
    $file = $queue.Dequeue()
    if (-not $seen.Add($file)) { continue }
    foreach ($reference in Get-LocalReferences $file) {
        $resolved = Resolve-LocalReference $reference $file
        if ($null -eq $resolved) { continue }
        if ($null -eq $resolved.Resolved) {
            $unresolved.Add([pscustomobject]@{
                From = [IO.Path]::GetRelativePath($resolvedWorkspace, $file).Replace('\', '/')
                Reference = $reference
            })
            continue
        }
        $queue.Enqueue($resolved.Resolved)
    }
}

$report = [pscustomobject]@{
    contract = 'ag1-dev-artifact-v1'
    workspace = $resolvedWorkspace
    required = $Artifact
    resolvedFiles = @($seen | Sort-Object | ForEach-Object { [IO.Path]::GetRelativePath($resolvedWorkspace, $_).Replace('\', '/') })
    missingRoots = @($missingRoots)
    unresolvedLocalReferences = @($unresolved)
    passed = $missingRoots.Count -eq 0 -and $unresolved.Count -eq 0
}
$report | ConvertTo-Json -Depth 5
if (-not $report.passed) { exit 1 }
