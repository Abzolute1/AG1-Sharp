function Get-Total {
    param($Items)
    ($Items | Measure-Object -Property Price -Sum).Sum
}