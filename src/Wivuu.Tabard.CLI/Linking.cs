namespace Wivuu.Tabard.Cli;

/// <summary>
/// Whether tabard points ~/.claude and ~/.claude.json at the current Claude Code profile, so that a
/// bare 'claude' follows it. On unless ~/.tabard/unlinked exists.
///
/// Off is for a bare 'claude' that should keep a config of its own - an IDE extension, or the
/// desktop app signed in to another account. Launches through tabard are the same either way: they
/// get their profile through CLAUDE_CONFIG_DIR, not through the links.
/// </summary>
internal static class Linking
{
    /// <summary>Absent is on, which is how tabard behaved before this could be turned off.</summary>
    public static bool IsOn() => !File.Exists(Paths.UnlinkedFile);

    /// <summary>Records the choice and nothing else - moving the links is
    /// <see cref="ProfileStore.StopLinking"/>'s and <see cref="ProfileStore.Relink"/>'s. Callers
    /// hold <see cref="ProfileStore.AcquireLock"/>.</summary>
    public static void Set(bool on)
    {
        if (on)
        {
            File.Delete(Paths.UnlinkedFile);
            return;
        }

        Directory.CreateDirectory(Paths.TabardRoot);
        File.WriteAllText(
            Paths.UnlinkedFile,
            "tabard leaves ~/.claude and ~/.claude.json alone while this file exists. "
                + "'tabard link on' removes it.\n"
        );
    }
}
