namespace Ag1.Cli.Setup;

/// <summary>The steps of an install, in the order <see cref="SetupRun.InstallAsync"/> takes them.</summary>
internal enum SetupStep
{
    /// <summary>
    /// Windows is new enough, this copy is not the installation itself, no folder setup works in is a link, and no AG1 program runs from
    /// the installation. What an interrupted setup left is put right first. Changes nothing else.
    /// </summary>
    CheckWindows,

    /// <summary>Every file of the release matches its manifest. Changes nothing.</summary>
    VerifyPayload,

    /// <summary>The release is copied into the staging folder beside the installation and the copy checked against the manifest. The installation is not touched.</summary>
    CopyFiles,

    /// <summary>The toolchain capability's read-and-execute entry on the staged <c>contained\</c>. The installation is not touched.</summary>
    AllowContained,

    /// <summary>The staged version is swapped in by two renames; the earlier version, moved aside, is deleted after.</summary>
    PlaceFiles,

    /// <summary>The programs folder on the user's own <c>PATH</c>.</summary>
    AddToPath,

    /// <summary>The uninstall entry Windows lists under Settings, Apps.</summary>
    RegisterApp,

    /// <summary>The desktop makes its Start-menu shortcut.</summary>
    CreateShortcut,
}
