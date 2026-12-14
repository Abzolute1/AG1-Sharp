; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
AG1001 | Ag1.Authority | Warning | Single-use type shape
AG1002 | Ag1.Authority | Warning | Single-use value stored
AG1003 | Ag1.Authority | Warning | Use after consume
AG1004 | Ag1.Authority | Warning | Single-use value aliased
AG1005 | Ag1.Secrets | Warning | Secret escapes
AG1006 | Ag1.Concurrency | Warning | Blocking wait outside Main
