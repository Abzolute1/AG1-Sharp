# Reads a readings file. Each line is name,value: a name of letters, digits, hyphens or underscores, then a whole number.
# Blank lines and lines of any other form are skipped.
function Read-Readings {
    param([string]$Path)
    $readings = @()
    foreach ($line in Get-Content $Path) {
        if ($line.Trim() -match '^([\w-]+),(\d+)$') {
            $readings += [pscustomobject]@{ Name = $Matches[1]; Value = [int]$Matches[2] }
        }
    }
    return $readings
}
