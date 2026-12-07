namespace Wivuu.Tabard.Cli;

internal sealed record MigrationResult(bool Adopted, IReadOnlyList<string> Warnings)
{
    public static MigrationResult None { get; } = new(false, []);
}

internal sealed record RenameResult(Profile Profile, IReadOnlyList<string> Warnings);

internal static class ProfileStore
{
    public const string DefaultProfileName = "default";

    private const int MaxNameLength = 64;

    // Reserved on Windows even with an extension appended, and a profile store should stay portable.
    private static readonly string[] DeviceNames =
    [
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "COM1",
        "COM2",
        "COM3",
        "COM4",
        "COM5",
        "COM6",
        "COM7",
        "COM8",
        "COM9",
        "LPT1",
        "LPT2",
        "LPT3",
        "LPT4",
        "LPT5",
        "LPT6",
        "LPT7",
        "LPT8",
        "LPT9",
    ];

    /// <summary>
    /// Profiles are just directories, so nothing can drift out of sync with what is on disk.
    /// Metadata is not read here - most commands never display it, and ~/.claude.json can be
    /// tens of megabytes.
    /// </summary>
    public static List<Profile> List()
    {
        var profiles = new List<Profile>();
        if (!Directory.Exists(Paths.ProfilesRoot))
            return profiles;

        foreach (var dir in Directory.EnumerateDirectories(Paths.ProfilesRoot))
        {
            var name = Path.GetFileName(dir);
            if (string.IsNullOrEmpty(name) || name.StartsWith('.'))
                continue;

            profiles.Add(new Profile { Name = name, Dir = dir });
        }

        // The saved order first, then anything it does not name. Ordering by what was used last
        // would reshuffle the list on every launch, which is exactly what the numbered rows and
        // the picker's reorder mode exist to stop.
        // Ordinal, matching Find: two profiles differing only in case cannot both exist through
        // tabard, so an entry that fails to match here is a stale one, and a case-insensitive
        // lookup would instead give two distinct profiles the same rank - the unstable-Sort
        // hazard the tiebreak below exists to avoid.
        var order = Order();
        var rank = new Dictionary<string, int>(order.Count, StringComparer.Ordinal);
        for (var i = 0; i < order.Count; i++)
            rank[order[i]] = i;

        profiles.Sort(
            (a, b) =>
            {
                // A profile the order does not name - created since it was written, or created
                // outside tabard - lands in the tail rather than nowhere.
                var aRank = rank.TryGetValue(a.Name, out var ar) ? ar : int.MaxValue;
                var bRank = rank.TryGetValue(b.Name, out var br) ? br : int.MaxValue;
                if (aRank != bRank)
                    return aRank.CompareTo(bRank);

                // Ordinal tiebreak: names differing only in case must not compare equal, or an
                // unstable Sort would let them swap places between runs.
                var byName = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                return byName != 0 ? byName : string.CompareOrdinal(a.Name, b.Name);
            }
        );

        return profiles;
    }

    /// <summary>
    /// Exact match only. Matching case-insensitively here would let 'tabard rm Work' delete 'work'
    /// on a case-sensitive filesystem; Create() is what keeps the two from coexisting.
    /// </summary>
    public static Profile? Find(string name) =>
        List().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));

    public static string? LastUsed()
    {
        try
        {
            if (!File.Exists(Paths.LastUsedFile))
                return null;

            var value = File.ReadAllText(Paths.LastUsedFile).Trim();
            return value.Length == 0 ? null : value;
        }
        catch
        {
            return null;
        }
    }

    public static void SetLastUsed(string name)
    {
        Directory.CreateDirectory(Paths.TabardRoot);

        // Temp file plus rename: a half-written 'last' would point a bare 'claude' at nothing.
        var temp = $"{Paths.LastUsedFile}.{Environment.ProcessId}.tmp";
        File.WriteAllText(temp, name);
        File.Move(temp, Paths.LastUsedFile, overwrite: true);
    }

    /// <summary>
    /// The saved picker order, or empty. Fails soft like <see cref="LastUsed"/>: an order that
    /// cannot be read costs an alphabetical list, not a profile, and names in it that no longer
    /// exist are <see cref="List"/>'s problem to ignore rather than this one's to validate.
    /// </summary>
    public static List<string> Order()
    {
        var names = new List<string>();

        try
        {
            if (!File.Exists(Paths.OrderFile))
                return names;

            foreach (var line in File.ReadLines(Paths.OrderFile))
            {
                // First mention wins. A hand-edited file can name the same profile twice, and a
                // profile that appears in two places has no position at all.
                var name = line.Trim();
                if (name.Length > 0 && !names.Contains(name, StringComparer.Ordinal))
                    names.Add(name);
            }
        }
        catch
        {
            return [];
        }

        return names;
    }

    /// <summary>
    /// Records the order. Callers pass the profiles they are actually showing, so writing is also
    /// what prunes names that have gone away and keeps the file from growing without bound.
    /// </summary>
    public static void SetOrder(IEnumerable<string> names)
    {
        Directory.CreateDirectory(Paths.TabardRoot);

        // Path.GetInvalidFileNameChars() is only { '\0', '/' } on Unix, so a profile name can hold
        // a line break there and ValidateName allows it. One line per name has no way to say that,
        // and the halves would read back as two entries naming nothing - so it keeps no position
        // rather than corrupting its neighbours'.
        var lines = names.Where(name => name.AsSpan().IndexOfAny('\r', '\n') < 0);

        // Temp file plus rename, as for 'last': a half-written order would silently drop the
        // profiles past the truncation to the end of the list.
        var temp = $"{Paths.OrderFile}.{Environment.ProcessId}.tmp";
        File.WriteAllLines(temp, lines);
        File.Move(temp, Paths.OrderFile, overwrite: true);
    }

    /// <summary>Keeping the order in step is housekeeping - it must not fail the rename or the
    /// delete it is riding along with, both of which have already changed the disk.</summary>
    private static void TrySetOrder(IEnumerable<string> names)
    {
        try
        {
            SetOrder(names);
        }
        catch
        {
            // Worst case the profile falls to the end of the list and can be moved back.
        }
    }

    /// <summary>
    /// Serialises the 'record last used, then relink' pair against other tabard processes, which
    /// would otherwise interleave and leave ~/.claude and ~/.tabard/last naming different profiles.
    /// Best effort - a stuck lock must not stop someone launching Claude Code.
    /// </summary>
    public static IDisposable? AcquireLock()
    {
        try
        {
            Directory.CreateDirectory(Paths.TabardRoot);
        }
        catch
        {
            return null;
        }

        for (var attempt = 0; attempt < 50; attempt++)
        {
            try
            {
                return new FileStream(
                    Paths.LockFile,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None
                );
            }
            catch (IOException)
            {
                Thread.Sleep(20);
            }
            catch
            {
                return null;
            }
        }

        return null;
    }

    public static Profile Create(string name)
    {
        CheckName(name);

        var dir = Path.Combine(Paths.ProfilesRoot, name);
        Directory.CreateDirectory(dir);
        Harden(dir);

        return new Profile { Name = name, Dir = dir };
    }

    /// <summary>
    /// Throws if a new profile could not take this name. On its own so a prompt can reject a name
    /// while it is still being asked about, rather than after the questions that follow it.
    /// </summary>
    public static void CheckName(string name)
    {
        ValidateName(name);

        // Case-insensitive: 'work' and 'Work' can both exist on a case-sensitive filesystem, and
        // then no lookup can tell them apart safely.
        if (
            List()
                .FirstOrDefault(p =>
                    string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
                ) is
            { } clash
        )
        {
            throw new InvalidOperationException($"Profile '{clash.Name}' already exists.");
        }
    }

    /// <summary>A name <see cref="CheckName"/> will accept, for a prompt to offer as a starting
    /// point. Compared the way it compares, or the suggestion could be rejected.</summary>
    public static string SuggestName()
    {
        var taken = List().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!taken.Contains(DefaultProfileName))
            return DefaultProfileName;

        var number = 2;
        while (taken.Contains($"profile-{number}"))
            number++;

        return $"profile-{number}";
    }

    /// <summary>
    /// Renames a profile by moving its directory. The links are repointed only when they named this
    /// profile, because the path recorded in them stops existing here - anything else is another
    /// profile's link and none of our business. A profile another 'claude' has open should not be
    /// renamed: Windows refuses the move outright, and elsewhere that session is left resolving a
    /// path that is gone.
    /// </summary>
    public static RenameResult Rename(Profile profile, string newName)
    {
        ValidateName(newName);

        if (string.Equals(profile.Name, newName, StringComparison.Ordinal))
            return new RenameResult(profile, []);

        // Same rule as Create - two names differing only in case must not coexist - except that
        // recasing a profile is exactly that comparison against itself, and has to be allowed.
        if (
            List()
                .FirstOrDefault(p =>
                    !string.Equals(p.Name, profile.Name, StringComparison.Ordinal)
                    && string.Equals(p.Name, newName, StringComparison.OrdinalIgnoreCase)
                ) is
            { } clash
        )
        {
            throw new InvalidOperationException($"Profile '{clash.Name}' already exists.");
        }

        // Read these while the old path is still the one on disk.
        var linked =
            Links.PointsAt(Paths.ClaudeDir, profile.Dir)
            || Links.PointsAt(Paths.ClaudeJson, profile.ClaudeJsonFile);

        var target = Path.Combine(Paths.ProfilesRoot, newName);
        MoveProfile(profile.Dir, target);

        var renamed = new Profile { Name = newName, Dir = target };

        using var guard = AcquireLock();

        if (string.Equals(LastUsed(), profile.Name, StringComparison.Ordinal))
            SetLastUsed(newName);

        // The order names profiles, so a rename has to be carried over. Rewritten in place rather
        // than appended: keeping the position is the whole point of having saved one.
        var order = Order();
        var at = order.IndexOf(profile.Name);
        if (at >= 0)
        {
            order[at] = newName;
            TrySetOrder(order);
        }

        DirectoryMemory.RenameProfile(profile.Name, newName);
        Sbx.MoveImage(profile.Name, newName);
        Harnesses.RenameProfile(profile.Name, newName);
        var usedSbx = Sandboxes.For(profile.Name) is SbxSandbox;
        Companions.RenameProfile(profile.Name, newName);
        SandboxOptions.RenameProfile(profile.Name, newName);

        var warnings = new List<string>();

        // The setting follows the profile. Docker sandboxes cannot: sbx fixed their mounts at the old
        // path, so the next launch makes new ones and the old ones are left for 'sbx rm'. srt keeps
        // nothing between launches, so there is nothing to leave.
        if (Sandboxing.IsOn(profile.Name))
        {
            Sandboxing.RenameProfile(profile.Name, newName);
        }

        if (Sandboxing.IsOn(newName) && usedSbx)
        {
            warnings.Add(
                $"'{profile.Name}' had Docker sandboxes, which still point at its old directory. "
                    + "Remove them with 'sbx ls' and 'sbx rm'; the next launch makes new ones."
            );
        }

        if (linked)
            warnings.AddRange(Relink(renamed));

        return new RenameResult(renamed, warnings);
    }

    /// <summary>
    /// A plain rename, except when only the case changes: on a case-insensitive filesystem the
    /// destination already exists - it is the source - and Directory.Move refuses. Going via a
    /// temporary name is the way round that, and the dotted name keeps it out of List() if we die
    /// half way.
    /// </summary>
    private static void MoveProfile(string source, string destination)
    {
        if (!string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
        {
            Directory.Move(source, destination);
            return;
        }

        var staging = Path.Combine(Paths.ProfilesRoot, $".renaming-{Guid.NewGuid():N}");
        Directory.Move(source, staging);

        try
        {
            Directory.Move(staging, destination);
        }
        catch
        {
            Directory.Move(staging, source); // Put it back rather than leave it invisible.
            throw;
        }
    }

    /// <summary>
    /// Deletes the profile directory first and drops the links only once that has succeeded, so a
    /// delete that fails part-way cannot strand ~/.claude. If the deleted profile was the linked
    /// one, ~/.claude is repointed at a survivor. Returns anything the caller should warn about.
    /// </summary>
    public static IReadOnlyList<string> Delete(Profile profile)
    {
        // Read these while the target still exists; both are needed after the directory is gone.
        var linkedDir = Links.PointsAt(Paths.ClaudeDir, profile.Dir);
        var linkedJson = Links.PointsAt(Paths.ClaudeJson, profile.ClaudeJsonFile);

        Directory.Delete(profile.Dir, recursive: true);

        if (linkedDir)
            Links.Unlink(Paths.ClaudeDir);

        if (linkedJson)
            Links.Unlink(Paths.ClaudeJson);

        if (string.Equals(LastUsed(), profile.Name, StringComparison.Ordinal))
        {
            try
            {
                File.Delete(Paths.LastUsedFile);
            }
            catch
            {
                // Harmless if it lingers - List() tolerates a name that no longer exists.
            }
        }

        // Same reasoning: List() ignores an entry naming nothing, so this is tidiness rather than
        // correctness - but an order file that only ever grows is its own small mess.
        if (Order() is { Count: > 0 } order && order.Remove(profile.Name))
            TrySetOrder(order);

        var sandboxed = Sandboxing.IsOn(profile.Name) && Sandboxes.For(profile.Name) is SbxSandbox;

        // A block, closed before the acquire below: the lock is not reentrant, so holding it there
        // would spend AcquireLock's whole retry budget waiting on ourselves.
        using (AcquireLock())
        {
            DirectoryMemory.ForgetProfile(profile.Name);
            Sandboxing.ForgetProfile(profile.Name);
            Sbx.MoveImage(profile.Name, null);
            Harnesses.ForgetProfile(profile.Name);
            Companions.ForgetProfile(profile.Name);
            SandboxOptions.ForgetProfile(profile.Name);
        }

        // Not removed for you: tabard cannot tell its sandboxes apart from ones made by hand
        // without asking sbx about every one, and a sandbox can hold work that is not anywhere else.
        List<string> notes = sandboxed
            ?
            [
                $"'{profile.Name}' may have left Docker sandboxes behind. See 'sbx ls' to remove them.",
            ]
            : [];

        if (!linkedDir && !linkedJson)
            return notes;

        using var guard = AcquireLock();

        var survivor = (LastUsed() is { } name ? Find(name) : null) ?? List().FirstOrDefault();
        if (survivor is null)
            return notes; // Nothing left to point at, and an absent ~/.claude is the honest state.

        SetLastUsed(survivor.Name);
        return [.. notes, .. Relink(survivor)];
    }

    /// <summary>
    /// Points ~/.claude and ~/.claude.json at the given profile, creating the links if they are
    /// absent. Anything tabard did not put there - a real file or directory, or a link aimed outside
    /// the profile store - belongs to the user and is left alone. Does nothing at all while linking
    /// is off (<see cref="Linking"/>). Returns what could not be done.
    /// </summary>
    public static IReadOnlyList<string> Relink(Profile profile)
    {
        // Here rather than at each caller, so the relink a delete or rename does on its way out
        // cannot put back a link the user asked to be rid of.
        if (!Linking.IsOn())
            return [];

        var warnings = new List<string>();
        var dir = Path.GetFullPath(profile.Dir);
        var json = Path.GetFullPath(profile.ClaudeJsonFile);
        var claudeDir = Classify(Paths.ClaudeDir);

        // Backing out has to cover both links, or a bare 'claude' would read one profile's config
        // dir alongside another profile's .claude.json.
        if (
            claudeDir is Owner.Ours
            && !Links.PointsAt(Paths.ClaudeDir, dir)
            && WouldOrphanLocalInstall(profile, warnings)
        )
        {
            return warnings;
        }

        switch (claudeDir)
        {
            case Owner.Absent:
                Link(Paths.ClaudeDir, dir, "~/.claude", directory: true, warnings);
                break;

            case Owner.Ours when !Links.PointsAt(Paths.ClaudeDir, dir):
                Links.Unlink(Paths.ClaudeDir);
                Link(Paths.ClaudeDir, dir, "~/.claude", directory: true, warnings);
                break;

            case Owner.Foreign:
                warnings.Add(
                    "~/.claude is a link pointing outside ~/.tabard/profiles, so tabard left it alone. "
                        + $"A bare 'claude' will not follow your profile choice. {KeepItHint}"
                );
                break;

            case Owner.Occupied:
                warnings.Add(
                    "~/.claude is real content tabard did not create, so it was left alone. "
                        + $"A bare 'claude' will not follow your profile choice. {KeepItHint}"
                );
                break;
        }

        switch (Classify(Paths.ClaudeJson))
        {
            // Link it even though the file does not exist yet: Claude Code creates it on first
            // write and it lands inside the profile. Leaving the link at the previous profile
            // instead would cross-contaminate the two.
            case Owner.Absent:
                Link(Paths.ClaudeJson, json, "~/.claude.json", directory: false, warnings);
                break;

            case Owner.Ours when !Links.PointsAt(Paths.ClaudeJson, json):
                Links.Unlink(Paths.ClaudeJson);
                Link(Paths.ClaudeJson, json, "~/.claude.json", directory: false, warnings);
                break;

            case Owner.Foreign:
                warnings.Add(
                    "~/.claude.json is a link pointing outside ~/.tabard/profiles, so tabard left it "
                        + $"alone. {KeepItHint}"
                );
                break;

            // Usually a stray: anything that runs Claude Code without CLAUDE_CONFIG_DIR - the
            // desktop app, an IDE extension - creates one if it finds the path empty, as it is
            // while a file link cannot be made (Windows without Developer Mode). Once the profile
            // has its own copy, "move it there" would overwrite the profile's state.
            case Owner.Occupied:
                warnings.Add(
                    "~/.claude.json is a real file tabard did not create, so it was left alone - a "
                        + "bare 'claude' (the desktop app and IDE extensions too) keeps its own state "
                        + "there instead of following your profile. "
                        + (
                            Path.Exists(json)
                                ? "Rename it aside and the next launch links it; moving it to "
                                    + $"{json} would overwrite this profile's own. "
                                : $"Move it to {json} if you want this profile to own it, or "
                                    + "rename it aside and the next launch links it. "
                        )
                        + KeepItHint
                );
                break;
        }

        return warnings;
    }

    /// <summary>The way out of a warning that would otherwise repeat on every launch, for someone
    /// who meant it. Both paths, never one: a bare 'claude' reading one profile's config dir
    /// beside another .claude.json is the mix <see cref="Relink"/> works to avoid.</summary>
    private const string KeepItHint =
        "Run 'tabard link off' to leave ~/.claude and ~/.claude.json alone and stop this warning.";

    /// <summary>
    /// Turns linking off: records the choice, then drops whichever of ~/.claude and ~/.claude.json
    /// are tabard's links. Anything else at those paths was never tabard's and stays. Refuses,
    /// changing nothing, when ~/.claude holds a migrate-installer install the claude command runs
    /// from. Callers hold <see cref="AcquireLock"/>.
    /// </summary>
    public static (IReadOnlyList<string> Removed, IReadOnlyList<string> Stuck) StopLinking()
    {
        if (
            Classify(Paths.ClaudeDir) is Owner.Ours
            && Links.ResolveTarget(Paths.ClaudeDir) is { } current
            && Directory.Exists(Path.Combine(current, "local"))
        )
        {
            throw new InvalidOperationException(
                "~/.claude holds a migrate-installer install (local/) that the 'claude' command runs "
                    + "from, so removing the link would break it. Reinstall Claude Code with its "
                    + "native installer, then turn linking off."
            );
        }

        // The choice first: a link that will not come away is still one no later launch moves.
        Linking.Set(false);

        var removed = new List<string>();
        var stuck = new List<string>();

        foreach (
            var (path, label) in new[]
            {
                (Paths.ClaudeDir, "~/.claude"),
                (Paths.ClaudeJson, "~/.claude.json"),
            }
        )
        {
            if (Classify(path) is not Owner.Ours)
                continue;

            Links.Unlink(path);
            (Links.IsLink(path) ? stuck : removed).Add(label);
        }

        return (removed, stuck);
    }

    /// <summary>What is at ~/.claude or ~/.claude.json, in words, for 'tabard link'.</summary>
    public static string Describe(string path) =>
        Links.ResolveTarget(path) is { } target ? $"-> {Paths.Pretty(target)}"
        : Directory.Exists(path) ? "a directory of its own"
        : File.Exists(path) ? "a file of its own"
        : "nothing there";

    /// <summary>True if a first run would adopt ~/.claude. Reads only, so 'tabard ls' can say so
    /// without performing the move. Never while linking is off: adopting moves ~/.claude into the
    /// store, and nothing would link it back.</summary>
    public static bool WouldAdopt() =>
        Linking.IsOn()
        && !AnyProfiles()
        && Directory.Exists(Paths.ClaudeDir)
        && !Links.IsLink(Paths.ClaudeDir);

    /// <summary>
    /// First run only: adopt an existing login as the 'default' profile by moving
    /// ~/.claude into the store and linking the original path back at it. Moving rather
    /// than copying keeps tokens, expiry and history intact with no second copy to go stale.
    /// </summary>
    public static MigrationResult AdoptExistingIfNeeded()
    {
        Directory.CreateDirectory(Paths.ProfilesRoot);
        Harden(Paths.TabardRoot);

        // Nothing to adopt: fresh install, or already linked by a previous run.
        if (!WouldAdopt())
            return MigrationResult.None;

        var warnings = new List<string>();
        var target = Path.Combine(Paths.ProfilesRoot, DefaultProfileName);

        try
        {
            MoveDirectory(Paths.ClaudeDir, target, warnings);
        }
        catch (Exception ex)
        {
            throw new IOException(
                $"could not move ~/.claude into {target} ({ex.Message}) - your ~/.claude was left "
                    + "where it is. Quit any running 'claude', check there is disk space, then try again.",
                ex
            );
        }

        Harden(target);
        AdoptClaudeJson(target, warnings);

        // The links themselves are Relink's job, and every caller of this reaches it.
        return new MigrationResult(true, warnings);
    }

    private static void AdoptClaudeJson(string profileDir, List<string> warnings)
    {
        var inProfile = Path.Combine(profileDir, ".claude.json");

        try
        {
            if (!File.Exists(Paths.ClaudeJson) || Links.IsLink(Paths.ClaudeJson))
                return;

            // The file at ~/.claude.json is the one Claude Code actually reads, so it wins.
            // Anything that came along inside the config dir is a vestige of an older layout;
            // keep it, but under a name nothing will load.
            if (File.Exists(inProfile))
            {
                var backup = Unique(inProfile + ".vestigial");
                File.Move(inProfile, backup);
                warnings.Add(
                    $"the adopted config dir had its own .claude.json; kept it as {backup}."
                );
            }

            File.Move(Paths.ClaudeJson, inProfile);
        }
        catch (Exception ex)
        {
            warnings.Add($"could not adopt ~/.claude.json ({ex.Message}).");
        }
    }

    private static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Profile name cannot be empty.");

        if (name.Length > MaxNameLength)
            throw new ArgumentException(
                $"Profile name is too long - keep it under {MaxNameLength} characters."
            );

        if (
            name.StartsWith('.')
            || name is "." or ".."
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || name.Contains('/')
            || name.Contains('\\')
            || name.EndsWith('.')
            || name.EndsWith(' ')
            || IsDeviceName(name)
        )
        {
            throw new ArgumentException($"'{name}' is not a valid profile name.");
        }
    }

    private static bool IsDeviceName(string name)
    {
        var dot = name.IndexOf('.');
        var stem = dot < 0 ? name : name[..dot];
        return DeviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase);
    }

    private static bool AnyProfiles() =>
        Directory.Exists(Paths.ProfilesRoot)
        && Directory.EnumerateDirectories(Paths.ProfilesRoot).Any();

    private enum Owner
    {
        Absent,
        Ours,
        Foreign,
        Occupied,
    }

    private static Owner Classify(string path)
    {
        if (Links.ResolveTarget(path) is { } target)
            return Links.IsInside(target, Paths.ProfilesRoot) ? Owner.Ours : Owner.Foreign;

        return Path.Exists(path) ? Owner.Occupied : Owner.Absent;
    }

    private static void Link(
        string linkPath,
        string target,
        string label,
        bool directory,
        List<string> warnings
    )
    {
        string error;
        var created = directory
            ? Links.TryCreateDirectoryLink(linkPath, target, out error)
            : Links.TryCreateFileLink(linkPath, target, out error);

        if (created)
            return;

        warnings.Add(
            $"could not link {label} at {target} ({error}). tabard itself still works - only a bare "
                + "'claude' is affected. On Windows, enable Developer Mode to allow links, or run "
                + "'tabard link off' to stop trying."
        );
    }

    /// <summary>
    /// 'claude migrate-installer' puts the binary in ~/.claude/local and points ~/.local/bin/claude
    /// at it, so repointing ~/.claude at a profile without one breaks the claude command machine-wide
    /// - including tabard's own launch. Refusing costs only the bare-'claude' convenience, because this
    /// session still gets the profile through CLAUDE_CONFIG_DIR.
    /// </summary>
    private static bool WouldOrphanLocalInstall(Profile profile, List<string> warnings)
    {
        if (
            Links.ResolveTarget(Paths.ClaudeDir) is not { } current
            || !Directory.Exists(Path.Combine(current, "local"))
            || Directory.Exists(Path.Combine(profile.Dir, "local"))
        )
        {
            return false;
        }

        warnings.Add(
            $"~/.claude holds a migrate-installer install (local/) and '{profile.Name}' does not, so "
                + "repointing it would break the 'claude' command. Left it where it was - this session "
                + "still uses the profile via CLAUDE_CONFIG_DIR."
        );

        return true;
    }

    private static string Unique(string path)
    {
        if (!Path.Exists(path))
            return path;

        for (var n = 2; n < 1000; n++)
        {
            var candidate = $"{path}.{n}";
            if (!Path.Exists(candidate))
                return candidate;
        }

        return $"{path}.{Guid.NewGuid():N}";
    }

    private static void Harden(string dir)
    {
        if (OperatingSystem.IsWindows())
            return;

        try
        {
            // 0700 - these directories hold OAuth tokens.
            File.SetUnixFileMode(
                dir,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }
        catch
        {
            // Best effort.
        }
    }

    private static void MoveDirectory(string source, string destination, List<string> warnings)
    {
        try
        {
            Directory.Move(source, destination);
            return;
        }
        catch (IOException)
        {
            // Almost always a cross-volume rename, which POSIX and Win32 both refuse. Anything
            // else that lands here has changed nothing either, so guessing wrong costs a copy.
        }

        // Stage into a sibling of the profiles root: a copy that dies part-way must not leave a
        // half-populated profiles/default behind, because that looks adopted and is never retried.
        var staging = Path.Combine(Paths.TabardRoot, $".incoming-{Guid.NewGuid():N}");
        try
        {
            CopyDirectory(source, staging);
            Directory.Move(staging, destination);
        }
        catch
        {
            try
            {
                Directory.Delete(staging, recursive: true);
            }
            catch
            {
                // Invisible to List() where it is, so not worth failing over.
            }

            throw;
        }

        try
        {
            Directory.Delete(source, recursive: true);
        }
        catch (Exception ex)
        {
            warnings.Add(
                $"copied ~/.claude into the profile but could not remove the original ({ex.Message}); "
                    + "delete it by hand once you are happy with the new profile."
            );
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            var target = Path.Combine(destination, entry.Name);

            // Recreate links rather than following them: ~/.claude/local is an npm tree full of
            // symlinked bins, and the source is deleted once this returns.
            if (entry.LinkTarget is { } linkTarget)
            {
                if (entry is DirectoryInfo)
                    Directory.CreateSymbolicLink(target, linkTarget);
                else
                    File.CreateSymbolicLink(target, linkTarget);
            }
            else if (entry is DirectoryInfo)
            {
                CopyDirectory(entry.FullName, target);
            }
            else
            {
                File.Copy(entry.FullName, target, overwrite: true);
            }
        }
    }
}
