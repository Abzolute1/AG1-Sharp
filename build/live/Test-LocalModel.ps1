<#
.SYNOPSIS
    The live check of the installed app with the local model (plan revision 141): from a cold start, through the app's own
    window, a new session's first message gets the model's answer.

.DESCRIPTION
    Uses the real installed AG1 Sharp, the real local server of local-server.txt and the GPU, so it is run by hand, never by
    the gate. It needs AG1 Sharp closed and no local server running, so that the app must start the model itself; it opens the
    app from its Start-menu shortcut, presses New session, sends a message at once (while the model is still loading), and
    waits for the answer through UI Automation. The app is opened through Explorer, never as a child of this script: a script
    run from inside a packaged app (such as the Claude app) would pass its package to the child, whose writes under AppData
    Windows then keeps in that package's private copy, a different data folder from the person's own (found on 2026-12-01: the
    check passed against a copy the owner's launches never saw). It closes the app at the end, which ends the server. Exit 0 when the answer
    came and the model button names the served model; 1 otherwise; 2 when the machine was not in the state it needs.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File build\live\Test-LocalModel.ps1
#>
param(
    [int]$TimeoutSeconds = 300
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$A = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$Words = 'the local model answers'

function Find-ById($window, [string]$id) {
    $window.FindFirst($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::AutomationIdProperty, $id)))
}

function Get-Texts($window) {
    $window.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($A::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))) |
        ForEach-Object { $_.Current.Name } | Where-Object { $_ }
}

$shortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\AG1 Sharp.lnk'
if (-not (Test-Path $shortcut)) { Write-Output 'AG1 Sharp is not installed (no Start-menu shortcut).'; exit 2 }
if (@(Get-Process ag1s-desktop, llama-server -ErrorAction SilentlyContinue).Count -gt 0) {
    Write-Output 'Close AG1 Sharp and any llama-server first: the check needs the app to start the model itself.'
    exit 2
}

$started = Get-Date
function Seconds { [int]((Get-Date) - $started).TotalSeconds }
& explorer.exe $shortcut
$window = $null
$new = $null
while ($null -eq $new -and (Seconds) -lt 60) {
    Start-Sleep -Milliseconds 500
    $app = Get-Process ag1s-desktop -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($app) { $window = $A::RootElement.FindFirst($Scope::Children, (New-Object System.Windows.Automation.PropertyCondition($A::ProcessIdProperty, $app.Id))) }
    if ($window) {
        $candidate = Find-ById $window 'sidebar.new-session'
        if ($candidate -and $candidate.Current.IsEnabled) { $new = $candidate }
    }
}

if ($null -eq $new) { Write-Output "The app's New session did not become available within 60 s."; exit 1 }
Write-Output "New session available at $(Seconds) s"
$new.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
$box = $null
while ((Seconds) -lt 90) {
    Start-Sleep -Milliseconds 250
    $box = Find-ById $window 'composer.input'
    if ($box -and $box.Current.IsEnabled) { break }
}

$box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue("Reply with exactly the words: $Words")
(Find-ById $window 'composer.send').GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Write-Output "Sent at $(Seconds) s; llama-server running: $(@(Get-Process llama-server -ErrorAction SilentlyContinue).Count)"

$answer = $null
$failure = $null
while ($null -eq $answer -and $null -eq $failure -and (Seconds) -lt $TimeoutSeconds) {
    Start-Sleep -Seconds 2
    $texts = Get-Texts $window
    $answer = $texts | Where-Object { $_ -match "^$Words" } | Select-Object -First 1
    $failure = $texts | Where-Object { $_ -match 'turn failed|could not be reached|did not start|AG1-' } | Select-Object -First 1
}

$model = ((Find-ById $window 'composer.model').FindAll($Scope::Subtree, [System.Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ -and $_ -ne 'The model' }) -join ' '
$speed = Get-Texts $window | Where-Object { $_ -match 'tokens/s' } | Select-Object -Last 1
Write-Output "Done at $(Seconds) s"
Write-Output "Answer: $answer"
Write-Output "Failure: $failure"
Write-Output "Model button: $model"
Write-Output "Measured: $speed"

Get-Process ag1s-desktop -ErrorAction SilentlyContinue | ForEach-Object { [void]$_.CloseMainWindow() }
$passed = $answer -and -not $failure -and $model -and $model -notmatch 'not reached|No model|Starting|did not start'
if ($passed) { Write-Output 'PASS'; exit 0 }
Write-Output 'FAIL'
exit 1
