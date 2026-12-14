function Get-Initials {
    param([string]$Text) (($Text -split '\s+' | Where-Object { $_ } | ForEach-Object { $_.Substring(0, 1).ToUpper() }) -join '')
}
