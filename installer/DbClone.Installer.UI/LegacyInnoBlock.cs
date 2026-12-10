namespace DbClone.Installer;

/// <summary>
/// The one rule that makes a legacy Inno Setup installation an error instead of
/// a location to migrate into: a found record stops the installation, and the
/// wizard and the silent flow say the same thing and report the same failure
/// code. The package blocks the same record itself (Package.wxs, the
/// INNOINSTALLLOCATION launch condition), so neither distribution format can
/// install beside it.
/// </summary>
internal static class LegacyInnoBlock
{
    /// <summary>
    /// ERROR_INSTALL_FAILURE: the installation never started, and nothing on the
    /// machine changed except this exit code - not a user cancel, so a caller
    /// that launched Setup (the application's update flow) reports a failure.
    /// </summary>
    public const int ExitCode = 1603;

    /// <summary>
    /// Sentence shown by the wizard and recorded by the silent flow, naming the
    /// folder the blocked installation occupies.
    /// </summary>
    public static string Message(string folder) =>
        $"DbClone is still installed by the previous Inno Setup installer at {folder}. " +
        "Uninstall it from Settings > Apps, then run this installer again.";
}
