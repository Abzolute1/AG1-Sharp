# strengthen-tests (bundled skill): notes for maintainers

Not shipped to the model as text. The model gets `SKILL.md`'s body (about 1,220 estimated tokens at a third of a
character each) and may read `example/` through `${CLAUDE_SKILL_DIR}`.

## Files

| File | What it is | Reaches the model |
| --- | --- | --- |
| `SKILL.md` | When a strength check fails: how to read its receipt, one test per change not noticed, the assertion that catches each operator class `MutationSites` generates, what not to do, changes that cannot alter behaviour, the 900 s limit, and that a rerun on unchanged work is no new attempt. | body |
| `example/src/price.mjs` | A 14-line module with 13 sites, all of them measured (fewer than 20). | readable |
| `example/test/price.weak.test.mjs` | Tests that pass and catch 7 of 13. | readable |
| `example/not-noticed.txt` | The first line of the real check's result for the weak tests, `…` for the lines that vary (sites, seed, time, guidance), and its six changes not noticed, exactly as rendered. | readable |
| `example/test/price.strong.test.mjs` | The strengthened tests: 13 of 13, the module unchanged. | readable |
| `README.md` | This file. | no |

## Kept true

`tests/Ag1.ToolHost.Tests/Contained/StrengthSkillExampleTests.cs` runs the real strength check in a write-tier
container on the stock Node over `example/`: with the weak tests the result must start with `not-noticed.txt`'s first
line and contain its list of changes exactly; with the strong tests it must pass with every change caught. If the
operators, the receipt's wording or the bar change, that test fails and this skill must be brought up to date, the
table in `SKILL.md` with it.

```powershell
dotnet test tests\Ag1.ToolHost.Tests\Ag1.ToolHost.Tests.csproj --filter "FullyQualifiedName~StrengthSkillExampleTests"
```
