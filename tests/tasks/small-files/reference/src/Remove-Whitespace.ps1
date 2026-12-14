function Remove-Whitespace {
    param([string]$Text) $Text -replace '\s', ''
}
