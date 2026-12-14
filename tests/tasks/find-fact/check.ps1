param([string]$Workspace, [string]$Task, [string]$Final)
if ($Final -notmatch '\b8443\b') { "the answer does not say 8443: $Final"; exit 1 }
if ($Final -notmatch 'staging[/\\]service\.ini') { 'the answer does not name config/staging/service.ini'; exit 1 }
exit 0