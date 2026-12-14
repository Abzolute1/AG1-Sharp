function Test-Palindrome {
    param([string]$Text) $t = $Text.ToLower(); $a = $t.ToCharArray(); [array]::Reverse($a); $t -eq (-join $a)
}
