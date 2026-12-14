function ConvertTo-Title {
    param([string]$Text)
    ($Text -split ' ' | ForEach-Object { if ($_.Length) { $_.Substring(0, 1).ToUpper() + $_.Substring(1).ToLower() } }) -join ' '
}