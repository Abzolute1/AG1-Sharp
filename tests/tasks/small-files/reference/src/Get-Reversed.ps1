function Get-Reversed {
    param([string]$Text) $a = $Text.ToCharArray(); [array]::Reverse($a); -join $a
}
