function ConvertTo-Slug {
    param([string]$Text) (($Text.ToLower() -replace '[^a-z0-9]+', '-').Trim('-'))
}
