# Starts the local model's trial of the code-to-video skill through the AG1-dev supervised runner (machine paths of
# the AG1-dev box). Used for c2v-005 and c2v-006.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File Start-CodeToVideoTrial.ps1 -SkillDir <skills\code-to-video> -Name c2v-007 -WhatIf
#   powershell -NoProfile -ExecutionPolicy Bypass -File Start-CodeToVideoTrial.ps1 -SkillDir <skills\code-to-video> -Name c2v-007
#
# Same pattern as Start-CodeToVideo.ps1. The skills mechanism is not merged, so this stands in for it:
#  - it creates the workspace C:\AG1-dev-workspaces\<Name> (never reuses an existing folder);
#  - it puts the files the skill ships (SKILL.md and starter\, not README.md) in the workspace under
#    .skills\code-to-video\, the only place the sandboxed model can read them; with the real mechanism they live
#    elsewhere;
#  - the goal text is SKILL.md's body with $ARGUMENTS and ${CLAUDE_SKILL_DIR} put in, as the harness would give it
#    (written to runs\<Name>-goal.md for the record);
#  - the runner command is written to runs\<Name>-start.ps1 and run by PowerShell 7 (no encoded command lines).
# It never calls ag1s itself and never starts a model server.
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory)][string]$SkillDir,
    [Parameter(Mandatory)][string]$Name,
    [string]$Arguments = 'a 20 to 30 second explainer of how binary search finds a number in a sorted list (an animated diagram, not a title film)',
    [ValidateSet('llamacpp', 'strata')][string]$ModelEngine = 'strata',
    [string]$NodeRuntimeProfile = 'stock'
)
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$runner = (Join-Path $env:USERPROFILE 'Documents\AG1-dev\build\Invoke-DevSupervisedRun.ps1')
$pwsh = (Join-Path $env:USERPROFILE '.cache\codex-runtimes\codex-primary-runtime\dependencies\native\powershell\pwsh.exe')
$workspace = Join-Path 'C:\AG1-dev-workspaces' $Name
$SkillDir = (Resolve-Path -LiteralPath $SkillDir).ProviderPath
$skillInWorkspace = Join-Path $workspace '.skills\code-to-video'

foreach ($required in @($runner, $pwsh, (Join-Path $SkillDir 'SKILL.md'), (Join-Path $SkillDir 'starter\test\film.test.mjs'))) {
    if (-not (Test-Path -LiteralPath $required)) { throw "Missing: $required" }
}
if (Test-Path -LiteralPath $workspace) { throw "Refusing to reuse an existing folder: $workspace" }

# The body: everything after the front matter, with the two substitutions the mechanism makes.
$skillText = [IO.File]::ReadAllText((Join-Path $SkillDir 'SKILL.md'))
$match = [regex]::Match($skillText, '\A---\r?\n.*?\r?\n---\r?\n', [Text.RegularExpressions.RegexOptions]::Singleline)
if (-not $match.Success) { throw 'SKILL.md has no front matter' }
$body = $skillText.Substring($match.Length).Trim()
$body = $body.Replace('$ARGUMENTS', $Arguments).Replace('${CLAUDE_SKILL_DIR}', $skillInWorkspace)
$goal = $body

$criteria = @(
    'The starter files were copied from the skill folder and are unchanged: CONTRACT.md, KIT.md, index.html, player.mjs, package.json, test/film.test.mjs, film/kit/ and recipes/.',
    'STORYBOARD.md was written before film/film.mjs and gives the recipe started from, the palette and kit parts used and, per scene, the time range, what is on screen, what moves, the exact words and the transition.',
    'npm test passes.',
    'A process shown step by step is computed in film/film.mjs with trace and stepTrack and exported as steps; every number shown as a fact comes from the owner, from a computation, or is marked as an example on screen.',
    'The film explains what the owner asked for, legibly, following the design rules (one idea per scene, still text while read, the kit''s sizes and one palette, eased motion, real transitions, literally true captions); no video file was rendered.'
)
$hard = @(
    'Follow the code-to-video instructions in the goal in order: copy the starter files, read CONTRACT.md, KIT.md and one recipe, write STORYBOARD.md, write film/film.mjs to the contract starting from that recipe and using the kit, run npm test and fix every failure, take pictures only of frames a test names or to choose between layouts, finish with how to watch and export.',
    'npm test must pass, the starter files (film/kit/ included) must stay exactly as copied, and no video file is rendered.'
)
$artifacts = @('STORYBOARD.md', 'film/film.mjs', 'index.html')

function ConvertTo-PsLiteral([string]$Text) { "'" + $Text.Replace("'", "''") + "'" }
function ConvertTo-PsArray([string[]]$Items) { (@($Items | ForEach-Object { ConvertTo-PsLiteral $_ }) -join ', ') }

$command = '& ' + (ConvertTo-PsLiteral $runner) +
    ' -Workspace ' + (ConvertTo-PsLiteral $workspace) +
    ' -Goal ' + (ConvertTo-PsLiteral $goal) +
    ' -Criterion ' + (ConvertTo-PsArray $criteria) +
    ' -HardRequirement ' + (ConvertTo-PsArray $hard) +
    ' -Artifact ' + (ConvertTo-PsArray $artifacts) +
    ' -NoLimit -ModelEngine ' + $ModelEngine + ' -NodeRuntimeProfile ' + (ConvertTo-PsLiteral $NodeRuntimeProfile)
$runs = (Join-Path $env:USERPROFILE 'Documents\AG1-dev\artifacts\code-to-video\runs')
$startScript = Join-Path $runs ($Name + '-start.ps1')
$goalFile = Join-Path $runs ($Name + '-goal.md')

Write-Output "Skill:     $SkillDir"
Write-Output "Workspace: $workspace (new); skill files at $skillInWorkspace"
Write-Output "Goal:      $($goal.Length) characters (saved to $goalFile)"
Write-Output "Host:      $pwsh -NoProfile -ExecutionPolicy Bypass -File $startScript"

if (-not $PSCmdlet.ShouldProcess($workspace, 'Create the workspace, place the skill files and start the AG1-dev goal run')) {
    Write-Output ''
    Write-Output $goal
    Write-Output 'Dry run: nothing was created and nothing was started.'
    return
}

New-Item -ItemType Directory -Path $skillInWorkspace -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $SkillDir 'SKILL.md') -Destination $skillInWorkspace
Copy-Item -LiteralPath (Join-Path $SkillDir 'starter') -Destination $skillInWorkspace -Recurse
$copied = @(Get-ChildItem -LiteralPath $workspace -Recurse -File -Force).Count
Write-Output "Placed the skill's files in $skillInWorkspace ($copied files)."

$null = New-Item -ItemType Directory -Force -Path $runs
$utf8 = New-Object Text.UTF8Encoding $true
[IO.File]::WriteAllText($goalFile, $goal, $utf8)
[IO.File]::WriteAllText($startScript, $command, $utf8)
& $pwsh -NoProfile -ExecutionPolicy Bypass -File $startScript
if ($LASTEXITCODE -ne 0) { throw "The runner failed with exit code $LASTEXITCODE; $workspace was created but the goal may not have started." }
