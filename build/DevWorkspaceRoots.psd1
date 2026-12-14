# The AG1-dev test workspace roots: the single source of truth for build\Invoke-DevSupervisedRun.ps1, which grants
# workspaces only below one of them, and build\Test-DevArtifactContract.ps1, which reads only below one of them.
# The first is current: new supervised workspaces belong there, off the Documents ancestry that native tools may
# enumerate. The second is the legacy root, kept so that runs captured there stay readable and controllable.
@{
    Roots = @(
        'C:\AG1-dev-workspaces'
        'C:\Users\you\Documents\AG1-dev-workspaces'
    )
}
