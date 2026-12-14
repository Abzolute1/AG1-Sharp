param([string]$Workspace, [string]$Task, [string]$Final)
if ($Final -notmatch 'app-6') { "the answer does not name app-6.log: $Final"; exit 1 }
if ($Final -notmatch 'quota') { 'the answer does not say what the error says'; exit 1 }
exit 0