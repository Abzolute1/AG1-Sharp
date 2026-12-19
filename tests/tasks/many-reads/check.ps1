param([string]$Workspace, [string]$Task, [string]$Final)
if ($Final -notmatch '(?i)\bapp-6\.log\b') { "the answer does not name app-6.log: $Final"; exit 1 }
if ($Final -notmatch '\bquota\b' -or $Final -notmatch '\bdata2\b' -or $Final -notmatch '\b(exceed\w*|over|full|reached)\b') { 'the answer does not say what the error says'; exit 1 }
exit 0