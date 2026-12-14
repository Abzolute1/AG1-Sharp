function Get-VowelCount {
    param([string]$Text) ([regex]::Matches($Text, '[aeiou]', 'IgnoreCase')).Count
}
