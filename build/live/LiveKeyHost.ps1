<#
.SYNOPSIS
    Shared by Set-LiveKey.ps1 and Remove-LiveKey.ps1 (live-test notes): prepares AG1 Sharp's own ag1s.exe and
    ag1s-host.exe for the live smoke gate's data folder, runs one `ag1s secret ...` command against that folder, and tidies up.

.DESCRIPTION
    Dot-sourced, never run on its own. Invoke-LiveKeyCommand:
      1. builds the gate (tests\Ag1.LiveSmoke, Release), which also publishes the contained tool host and probe;
      2. builds ag1s.exe and ag1s-host.exe side by side into <live folder>\key-host, the two contained executables in its
         contained\ folder: the layout of an installation, whose Host gives the owner role only to the ag1s.exe beside it;
      3. gives the toolchain capability read access to key-host\contained, the entry an installer adds (icacls, no elevation);
      4. with AG1S_DATA_DIR set to the gate's data folder (and AG1S_OFFLINE unset), runs ag1s.exe with the given arguments in this
         console, then `ag1s secret status provider anthropic`, then `ag1s host stop`;
      5. removes the access entry and puts the two variables back as they were.
    No value of any secret passes through this script: ag1s.exe reads it from the keyboard with nothing shown, and nothing here
    records the console.
#>

Set-StrictMode -Version Latest

function Get-LiveDataDir {
    Join-Path $env:USERPROFILE 'AG1 Sharp\live-smoke\data'
}

function Invoke-Ag1s {
    param([Parameter(Mandatory)] [string] $Ag, [Parameter(Mandatory)] [string[]] $Arguments)

    # In this console, not through a pipe: the hidden prompt and the approval screen need the console itself.
    $process = Start-Process -FilePath $Ag -ArgumentList $Arguments -NoNewWindow -PassThru
    $null = $process.Handle
    $process.WaitForExit()
    $process.ExitCode
}

function Invoke-LiveKeyCommand {
    param(
        [Parameter(Mandatory)] [string] $DataDir,
        [Parameter(Mandatory)] [string[]] $Arguments
    )

    $ErrorActionPreference = 'Stop'
    $root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $DataDir = [System.IO.Path]::GetFullPath($DataDir)
    if ($DataDir.StartsWith((Join-Path $env:LOCALAPPDATA 'AG1Sharp'), [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "The live smoke gate never uses your own AG1 Sharp data ($DataDir)."
    }

    $live = Split-Path -Parent $DataDir
    $bin = Join-Path $live 'key-host'
    $contained = Join-Path $bin 'contained'
    New-Item -ItemType Directory -Force $DataDir, $contained | Out-Null

    Write-Host 'Building the gate, ag1s.exe and ag1s-host.exe (Release)...'
    dotnet build (Join-Path $root 'tests\Ag1.LiveSmoke\Ag1.LiveSmoke.csproj') -c Release --nologo -v quiet | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'The gate did not build.' }
    foreach ($project in 'src\Ag1.Host\Ag1.Host.csproj', 'src\Ag1.Cli\Ag1.Cli.csproj') {
        # Framework-dependent, on the installed shared runtime: an AOT project's own build otherwise asks for the patched
        # runtime that only its published, self-contained binary carries (Directory.Build.targets). Restored as it is
        # everywhere else first, so that the property does not rewrite the project's lock file.
        dotnet restore (Join-Path $root $project) --nologo -v quiet | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "$project did not restore." }
        dotnet build (Join-Path $root $project) -c Release --nologo -v quiet --no-restore -p:PublishAot=false -o $bin | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "$project did not build." }
    }

    $gateDir = Join-Path $root 'tests\Ag1.LiveSmoke\bin\Release\net10.0-windows10.0.26100.0'
    Copy-Item -Force (Join-Path $gateDir 'probe\ag1s-toolhost.exe'), (Join-Path $gateDir 'probe\ag1s-probe.exe') $contained
    $gate = Join-Path $gateDir 'Ag1.LiveSmoke.exe'
    $sid = ([string](& $gate --toolchain-sid)).Trim()
    if ($sid -notmatch '^S-1-15-3-') { throw "The toolchain capability SID came out as '$sid'." }

    $ag = Join-Path $bin 'ag1s.exe'
    $saved = @{ AG1S_DATA_DIR = $env:AG1S_DATA_DIR; AG1S_OFFLINE = $env:AG1S_OFFLINE }
    icacls $contained /grant "*${sid}:(OI)(CI)(RX)" | Out-Null
    try {
        $env:AG1S_DATA_DIR = $DataDir
        Remove-Item Env:AG1S_OFFLINE -ErrorAction SilentlyContinue
        Write-Host "Data folder: $DataDir"
        $script:LiveKeyExit = Invoke-Ag1s $ag $Arguments
        $null = Invoke-Ag1s $ag @('secret', 'status', 'provider', 'anthropic')
        $null = Invoke-Ag1s $ag @('host', 'stop')
    }
    finally {
        icacls $contained /remove "*$sid" | Out-Null
        foreach ($name in @($saved.Keys)) {
            if ($null -eq $saved[$name]) { Remove-Item "Env:$name" -ErrorAction SilentlyContinue }
            else { Set-Item "Env:$name" $saved[$name] }
        }
    }
}

function Get-LiveCredentialPrefix {
    param([Parameter(Mandatory)] [string] $DataDir)

    # As WindowsVault.PrefixOf: the first 4 bytes of the SHA-256 of the full path, trailing separator removed, in upper case.
    $install = [System.IO.Path]::GetFullPath($DataDir).TrimEnd('\').ToUpperInvariant()
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $hash = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($install)) } finally { $sha.Dispose() }
    'AG1Sharp/' + (($hash[0..3] | ForEach-Object { $_.ToString('x2') }) -join '')
}
