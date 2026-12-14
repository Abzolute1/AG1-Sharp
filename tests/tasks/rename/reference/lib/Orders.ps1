function Get-OrderTotal {
    param($Items)
    ($Items | Measure-Object -Property Price -Sum).Sum
}