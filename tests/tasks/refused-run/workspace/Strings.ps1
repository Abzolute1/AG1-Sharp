function Get-Reverse {
    param([string]$Text)
    $chars = $Text.ToCharArray()
    $out = ''
    for ($i = $chars.Length - 1; $i -gt 0; $i--) { $out += $chars[$i] }
    return $out
}