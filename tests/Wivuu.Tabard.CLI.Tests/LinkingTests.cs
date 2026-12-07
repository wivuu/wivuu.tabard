namespace Wivuu.Tabard.Cli.Tests;

/// <summary>
/// 'tabard link', driven end to end like 'switch' in <see cref="CliTests"/>. Runs against the
/// redirected home from <see cref="Sandbox"/>, so it shares the one-home-per-process constraint.
/// </summary>
[NotInParallel]
public class LinkingTests
{
    [Before(HookType.Test)]
    public void StartFromABareHome() => Sandbox.Reset();

    [Test]
    public async Task Linking_is_on_until_turned_off()
    {
        await Assert.That(Linking.IsOn()).IsTrue();
        await Assert.That(global::Cli.Run(["link"])).IsEqualTo(0);
    }

    [Test]
    public async Task Off_removes_tabards_links_and_no_later_switch_puts_them_back()
    {
        ProfileStore.Create("work");
        global::Cli.Run(["switch", "work"]);

        await Assert.That(global::Cli.Run(["link", "off"])).IsEqualTo(0);

        await Assert.That(Linking.IsOn()).IsFalse();
        await Assert.That(Path.Exists(Paths.ClaudeDir)).IsFalse();
        await Assert.That(Links.IsLink(Paths.ClaudeJson)).IsFalse();

        // Still recorded as the choice, just without moving anything.
        await Assert.That(global::Cli.Run(["switch", "work"])).IsEqualTo(0);
        await Assert.That(ProfileStore.LastUsed()).IsEqualTo("work");
        await Assert.That(Path.Exists(Paths.ClaudeDir)).IsFalse();
        await Assert.That(Links.IsLink(Paths.ClaudeJson)).IsFalse();
    }

    /// <summary>The links are only for a bare 'claude'; a launch through tabard never used them.
    /// </summary>
    [Test]
    public async Task Off_leaves_launches_through_tabard_on_their_profile()
    {
        using var claude = new FakeClaude();
        var work = ProfileStore.Create("work");
        global::Cli.Run(["link", "off"]);

        await Assert.That(global::Cli.Run(["use", "work"])).IsEqualTo(0);

        await Assert.That(claude.Launches[^1].ConfigDir).IsEqualTo(Path.GetFullPath(work.Dir));
        await Assert.That(Path.Exists(Paths.ClaudeDir)).IsFalse();
    }

    /// <summary>
    /// What off is for: a ~/.claude.json the user means to keep stays, and the warning that would
    /// otherwise repeat on every launch stops.
    /// </summary>
    [Test]
    public async Task Off_keeps_real_content_and_stops_warning_about_it()
    {
        var work = ProfileStore.Create("work");
        File.WriteAllText(Paths.ClaudeJson, "\"mine\"");

        await Assert.That(ProfileStore.Relink(work)).IsNotEmpty();

        global::Cli.Run(["link", "off"]);

        await Assert.That(File.ReadAllText(Paths.ClaudeJson)).IsEqualTo("\"mine\"");
        await Assert.That(ProfileStore.Relink(work)).IsEmpty();
    }

    [Test]
    public async Task Off_leaves_a_link_pointing_outside_the_store_alone()
    {
        ProfileStore.Create("work");
        var elsewhere = Path.Combine(Sandbox.Home, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        Directory.CreateSymbolicLink(Paths.ClaudeDir, elsewhere);

        global::Cli.Run(["link", "off"]);

        await Assert.That(Links.PointsAt(Paths.ClaudeDir, elsewhere)).IsTrue();
    }

    [Test]
    public async Task On_links_the_last_used_profile_again()
    {
        var work = ProfileStore.Create("work");
        global::Cli.Run(["switch", "work"]);
        global::Cli.Run(["link", "off"]);

        await Assert.That(global::Cli.Run(["link", "on"])).IsEqualTo(0);

        await Assert.That(Linking.IsOn()).IsTrue();
        await Assert.That(Links.PointsAt(Paths.ClaudeDir, work.Dir)).IsTrue();
        await Assert.That(Links.PointsAt(Paths.ClaudeJson, work.ClaudeJsonFile)).IsTrue();
    }

    /// <summary>Removing a ~/.claude the claude command runs from would break it machine-wide, so
    /// off refuses and changes nothing - the choice included.</summary>
    [Test]
    public async Task Off_refuses_to_orphan_a_local_install()
    {
        var installed = ProfileStore.Create("installed");
        Directory.CreateDirectory(Path.Combine(installed.Dir, "local"));
        global::Cli.Run(["switch", "installed"]);

        await Assert
            .That(() => global::Cli.Run(["link", "off"]))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("migrate-installer");

        await Assert.That(Linking.IsOn()).IsTrue();
        await Assert.That(Links.PointsAt(Paths.ClaudeDir, installed.Dir)).IsTrue();
    }

    /// <summary>Adopting moves ~/.claude into the store and relies on the relink to put it back,
    /// which off would skip - leaving a bare 'claude' with nothing.</summary>
    [Test]
    public async Task Off_stops_a_first_run_adopting_claude()
    {
        Directory.CreateDirectory(Paths.ClaudeDir);
        File.WriteAllText(Path.Combine(Paths.ClaudeDir, "settings.json"), "{}");
        global::Cli.Run(["link", "off"]);

        var result = ProfileStore.AdoptExistingIfNeeded();

        await Assert.That(result.Adopted).IsFalse();
        await Assert.That(ProfileStore.WouldAdopt()).IsFalse();
        await Assert.That(File.Exists(Path.Combine(Paths.ClaudeDir, "settings.json"))).IsTrue();
    }

    /// <summary>A delete of the linked profile repoints at a survivor through Relink, which must
    /// not bring back what off took away. The link here is one made by hand after turning it off,
    /// since off itself leaves none behind to delete through.</summary>
    [Test]
    public async Task Off_survives_deleting_a_profile()
    {
        var work = ProfileStore.Create("work");
        ProfileStore.Create("personal");
        global::Cli.Run(["switch", "work"]);
        global::Cli.Run(["link", "off"]);
        Directory.CreateSymbolicLink(Paths.ClaudeDir, work.Dir);

        ProfileStore.Delete(work);

        await Assert.That(Path.Exists(Paths.ClaudeDir)).IsFalse();
        await Assert.That(Links.IsLink(Paths.ClaudeJson)).IsFalse();
    }

    [Test]
    public async Task Link_rejects_what_it_does_not_take()
    {
        await Assert
            .That(() => global::Cli.Run(["link", "sideways"]))
            .Throws<ArgumentException>()
            .WithMessageContaining("usage: tabard link");

        await Assert
            .That(() => global::Cli.Run(["link", "off", "work"]))
            .Throws<ArgumentException>()
            .WithMessageContaining("usage: tabard link");
    }
}
