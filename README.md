# tabard

[![CI](https://github.com/wivuu/wivuu.tabard/actions/workflows/ci.yml/badge.svg)](https://github.com/wivuu/wivuu.tabard/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/Wivuu.Tabard.svg)](https://www.nuget.org/packages/Wivuu.Tabard)

A profile switcher for coding agents: [Claude Code](https://docs.claude.com/en/docs/claude-code) and
[pi](https://github.com/badlogic/pi-mono). Launch your agent through `tabard` and pick which login,
settings and history it uses.

## Install

**macOS / Linux** — one line, no package manager:

```sh
curl -fsSL https://raw.githubusercontent.com/wivuu/wivuu.tabard/master/install.sh | sh
```

**Windows** — one line in PowerShell:

```powershell
irm https://raw.githubusercontent.com/wivuu/wivuu.tabard/master/install.ps1 | iex
```

**macOS / Linux** — Homebrew, from this repo's own tap:

```sh
brew tap wivuu/tabard https://github.com/wivuu/wivuu.tabard
brew install tabard
```

**Anywhere with .NET** — as a global .NET tool:

```sh
dotnet tool install -g Wivuu.Tabard
```

The scripts and Homebrew all install the same native binary, so none of them need a .NET runtime;
the scripts land it in `~/.local/bin` (`%LOCALAPPDATA%\Programs\tabard` on Windows, which they add
to your user PATH) after checking it against the release's own `SHA256SUMS.txt`. Re-run the same
line to upgrade — it installs over the copy already on your PATH, or tells you to use `brew` or
`dotnet tool` if one of those owns it. The .NET tool is portable IL instead: it needs the .NET 10
runtime (or newer) and lands in `~/.dotnet/tools`, which has to be on your PATH. The package id is
`Wivuu.Tabard` either way; the command is always plain `tabard`. For a raw binary or a build from
source, see [other ways to install](#other-ways-to-install).

## Usage

```sh
tabard                       # launch the profile last used in this folder
tabard select                # pick or create a profile, then launch it
tabard use work              # launch a specific profile
tabard switch work           # make a profile current, without launching
tabard add personal          # create a profile (Claude Code or pi)
tabard add local --pi        # a pi profile, without the question
tabard sandbox on work       # launch it inside a sandbox from now on
tabard ls                    # list profiles — never changes anything
```

| Command | What it does |
| --- | --- |
| `tabard [args...]` | Launch the profile last used in this folder, or ask if it is new |
| `tabard select [-- ...]` | Pick or create a profile, then launch |
| `tabard use <name> [-- ...]` | Launch a specific profile |
| `tabard switch [name]` | Make a profile current without launching: repoints `~/.claude`, or for pi sets it in this shell |
| `tabard link [on\|off]` | Whether a bare `claude` [follows that choice](#leaving-claude-alone) at all |
| `tabard add <name>` | Create a profile: Claude Code (Anthropic or [OpenRouter](#openrouter-profiles)) or [pi](#pi-profiles) |
| `tabard rm <name>` | Delete a profile |
| `tabard sandbox on\|off <name>` | Launch a profile in a [sandbox](#sandboxed-profiles) (srt or Docker), or not |
| `tabard ls` | List profiles |
| `tabard openrouter <cmd>` | Configure a Claude Code profile's [OpenRouter settings](#openrouter-profiles) |
| `tabard completion install` | Install [tab completion](#tab-completion) for zsh, bash or PowerShell |
| `tabard -- <args>` | Pass everything through to the profile's agent |

Arguments that aren't tabard's go to the agent the profile launches — `claude` or `pi`.
`tabard --help` and `tabard --version` are tabard's own; `tabard -- --help` and
`tabard -- --version` reach the agent's.

**First run** adopts your existing login, so there is nothing to set up: `~/.claude` is moved to
`~/.tabard/profiles/default` and linked back.

**In a folder tabard hasn't seen**, you get the selector, where the number beside a profile launches
it outright and the last row creates a new one. From then on, a bare `tabard` in that folder goes
straight into the profile you last used there:

```
  Select a profile

  1 > ■ work              claude  you@example.com  -  max  -  valid 7h
  2     personal          claude  you@example.org  -  pro  -  refresh due
  3     local             pi      ollama  -  qwen3-coder
      + new profile       name it, then log in or connect OpenRouter

  enter/1-9 launch   s ■ sandbox   o reorder   e edit   x x delete   q quit
```

**`e` edits the highlighted profile**: its name, whether it is sandboxed and how (off, srt or sbx,
with the sites an srt sandbox may reach or the image a Docker one is made from), and
a [command to run alongside it](#running-something-alongside) and a port to wait for. Each change is saved as you make it.

## Tab completion

```sh
tabard completion install
```

Tab now completes profile names, subcommands and flags — `tabard use <tab>` offers your profiles,
`tabard openrouter set work --<tab>` offers the model flags, and the flag after them offers model
slugs. zsh, bash and PowerShell are covered; the shell is taken from `$SHELL` unless you name one
(`tabard completion install bash`).

Installing writes the script to `~/.tabard/completions/` and appends one guarded line to your
`~/.zshrc` (`$ZDOTDIR` is honoured), your `~/.bashrc` — or `~/.bash_profile` on macOS, where a
terminal starts a login shell — or your PowerShell `$PROFILE`. It only ever appends, never
rewrites, and adds nothing twice, so it is safe to run again after an upgrade. Open a new shell to
pick it up.

The script also defines a `tabard` shell function, which passes everything straight through except
`tabard switch`: that it runs with an empty temporary file to write to, then exports
`PI_CODING_AGENT_DIR` from it, so [switching to a pi profile](#behaviour) reaches the shell. The file
is read as data and nothing else is exported from it. The script is a snapshot, so after upgrading
from a tabard without this, run `tabard completion install` again and open a new shell.

Homebrew installs the zsh and bash completions itself, so `brew install tabard` needs none of this —
except for that shell function, which only a sourced script defines. Run `tabard completion install`
too if you want `tabard switch` to follow pi profiles.

To load it without touching a startup file:

```sh
eval "$(tabard completion zsh)"                         # zsh
eval "$(tabard completion bash)"                        # bash
tabard completion pwsh | Out-String | Invoke-Expression # PowerShell
```

The script itself holds no list of profiles or commands — every tab press asks `tabard`, so a
profile you add or rename completes straight away and an upgrade needs no re-install.

## How it works

Both agents read their whole config root from one directory, and one environment variable redirects
all of it — settings, credentials, instructions, history:

| Agent | Default directory | Variable |
| --- | --- | --- |
| Claude Code | `~/.claude` | `CLAUDE_CONFIG_DIR` |
| pi | `~/.pi/agent` | `PI_CODING_AGENT_DIR` |

So tabard does **not** copy credentials in and out of those directories. Each profile is just a
directory under `~/.tabard/profiles/<name>`, and launching means setting the agent's variable and
exec'ing `claude` or `pi`. Two consequences worth understanding:

- **No sync-back problem.** Agents rotate refresh tokens in place. A design that copies
  credentials into the default directory on launch and copies them back on exit will silently kill saved
  profiles the first time a rotation isn't captured. Pointing at the directory avoids the whole class of bug.
- **Concurrent sessions work.** Two terminals, two profiles, no clobbering.

Profiles are discovered by listing directories, so the set of profiles can't drift out of sync
with what's actually on disk. There are three state files: `~/.tabard/last`, which records your
last choice so a bare `claude` can follow it; `~/.tabard/order`, one profile name per line, which
records the order you arranged the picker in; and `~/.tabard/directories.json`, which records the
profile each folder last launched. All three are hints over that directory listing — none can
conjure a profile that isn't there or hide one that is, so a name any of them holds for a profile
that has gone is simply ignored. Deleting any of them is harmless.

## Behaviour

First run *moves* `~/.claude` to `~/.tabard/profiles/default` and links `~/.claude` back at it.
Moving rather than copying keeps tokens and expiry intact with no second copy to go stale.
`~/.claude.json` gets the same treatment.

Each launch records its profile against the current folder, whether it came from `tabard`, `tabard
select`, `tabard use` or `tabard add`, and a bare `tabard` goes back to that profile. A folder means
that exact path: `repo/src` and `repo` are remembered separately, the same way Claude Code keeps its
per-project history. Without a remembered profile — a new folder, or one whose profile has since been
deleted — `tabard` behaves like `tabard select`. Only launches through tabard count; a plain `claude`
leaves no record.

`tabard select` always asks when there is a terminal, even with one profile or none, and it is how you
change a folder's profile. Choosing `+ new profile` asks for a name, offering one you can accept with
`enter`, then for a provider, and launches the result; `esc` at any step goes back to the list and
leaves nothing behind. With no terminal to ask on, such as in a pipe or CI, it can't ask: no profiles
creates `default` and launches, one profile launches, and more than one lists them and exits 130.

The picker keeps the order you put profiles in rather than floating whatever you launched last to
the top, so the frame is the same every run — same rows, same numbers, same cursor on row one.
Pressing `1`-`9` launches that profile in one keystroke. `o` enters reorder mode, where up/down
carry the highlighted profile instead of the cursor and `o` or `enter` are done; the new order is
saved as you go, so there is nothing to confirm and nothing to undo — move it back. A profile
created since you last arranged things, or created behind tabard's back, appears at the bottom
rather than pushing an arranged one down. Rows past the ninth get no number.

In the picker, `x` arms the highlighted row, a second `x` deletes it. Any other key disarms. `r` turns the
highlighted row into a text field holding its current name — `enter` renames the profile's directory, `esc`
leaves it alone, and a name that is already taken or would not travel is reported without leaving the field.
If the window is
too short for every profile the list scrolls and the help line says how many are off-screen; if
it is too short for a frame at all (under seven rows), tabard prints the list and asks you to name
one rather than draw something you can't read.

After a launch of a Claude Code profile, `~/.claude` is repointed at it, so a bare `claude`
invocation stays consistent with the last one — including a launch that came from a folder's memory
rather than a choice, so it moves as you work across folders. `tabard ls` never adopts or repoints
anything — it is safe to run first just to see what tabard would do.

`tabard switch` is that repointing on its own: it records the choice in `~/.tabard/last`, moves the
`~/.claude` and `~/.claude.json` links (for a Claude Code profile), and exits without starting anything. That's what you want
when the next `claude` is going to be typed by something other than tabard — an editor's integrated
terminal, a shell alias, a script. With a name it switches straight to it; without one it opens the
same picker, where `enter` and `1`-`9` switch instead of launching. It creates nothing, so there is
no `+ new profile` row, with no profiles yet it tells you to run `tabard add <name>`, and with exactly
one it just repairs the links. Since it starts nothing it doesn't change what a folder remembers, so a
later bare `tabard` in a folder that remembers another profile launches that one and moves the links
back.

Switching to a pi profile has no link to move: `~/.pi/agent` also holds the pi install itself, so
tabard never replaces it. Instead `tabard switch` sets `PI_CODING_AGENT_DIR` in the shell you run it
from, so a bare `pi` in that shell uses the profile — and only that shell: other terminals, your
editor and new shells keep using `~/.pi/agent`. A program cannot change its parent shell's
environment, so this is done by a small `tabard` shell function that comes with
[tab completion](#tab-completion) for bash and zsh. Without it, switching to a pi profile just
records the choice, and `tabard use <name>` launches it.

### Leaving `~/.claude` alone

`tabard link off` stops tabard moving `~/.claude` and `~/.claude.json`. It removes its own links at
both, leaves anything else there alone, and from then on neither launching nor switching touches
either path — so a bare `claude`, an IDE extension and the Claude desktop app keep a config of
their own. That suits one of those that should not share a profile: the desktop app signed in to
another account, say, whose sessions would otherwise read and write whichever profile you last
launched. Launches through tabard are unaffected, since each gets its profile through
`CLAUDE_CONFIG_DIR`.

With nothing linked, a bare `claude` starts from an empty config — put back one you set aside if you
want to carry on with it. A real `~/.claude` or `~/.claude.json` that was already there stays, and
tabard stops warning about it on every launch. The one refusal is a `~/.claude` holding a
`claude migrate-installer` install, which the `claude` command runs from: removing that link would
break it, so reinstall Claude Code with its native installer first.

The choice is kept as the file `~/.tabard/unlinked`. `tabard link on` deletes it and links the
current Claude Code profile straight away, and `tabard link` on its own says which way it is and
what each path holds now.

## OpenRouter profiles

A Claude Code profile does not have to be an Anthropic login. Claude Code will talk to
[OpenRouter](https://openrouter.ai) given the right environment, and since it reads `settings.json`
out of `CLAUDE_CONFIG_DIR`, that environment can live *inside the profile* — no wrapper, no
exported variables, and a bare `claude` behaves exactly like `tabard use <name>`.

For a Claude Code profile, `tabard add <name>` asks which provider you want. Picking OpenRouter runs a short wizard: the API
key (from `$OPENROUTER_API_KEY` if it is set, otherwise typed in with the echo masked), then how to
map Claude Code's model tiers, then a summary to confirm. The key is checked against OpenRouter
before anything is written, so a typo is caught there rather than on your first prompt.

What it writes to `~/.tabard/profiles/<name>/settings.json`:

```json
{
  "env": {
    "ANTHROPIC_BASE_URL": "https://openrouter.ai/api",
    "ANTHROPIC_AUTH_TOKEN": "sk-or-v1-...",
    "ANTHROPIC_API_KEY": "",
    "ANTHROPIC_DEFAULT_OPUS_MODEL": "~anthropic/claude-opus-latest",
    "ANTHROPIC_DEFAULT_SONNET_MODEL": "~anthropic/claude-sonnet-latest",
    "ANTHROPIC_DEFAULT_HAIKU_MODEL": "~anthropic/claude-haiku-latest",
    "ANTHROPIC_DEFAULT_FABLE_MODEL": "~anthropic/claude-fable-latest",
    "CLAUDE_CODE_SUBAGENT_MODEL": "~anthropic/claude-opus-latest"
  }
}
```

The empty `ANTHROPIC_API_KEY` is not an oversight — it stops Claude Code trying its own
authentication first. The five model slots default to OpenRouter's floating
`~vendor/model-latest` aliases so `/model opus|sonnet|haiku|fable` keeps meaning what it means and
nothing pins a version that ages out. `openrouter/auto` is offered too, if you would rather
OpenRouter picked per request.

The merge is non-destructive: every other key in `settings.json`, and every environment entry
tabard didn't set, is written back verbatim.

```
tabard openrouter add <name>    Create an OpenRouter profile and launch it
tabard openrouter set <name>    Change which models the profile uses
tabard openrouter key <name>    Replace the profile's API key
tabard openrouter show <name>   Print the settings, with the key redacted
tabard openrouter models [term] List the models OpenRouter offers
```

Everything the wizard asks can be given up front instead, which is what CI and dotfiles want:

```sh
tabard add cheap --openrouter --model qwen/qwen3-coder < /dev/null   # key from $OPENROUTER_API_KEY
tabard openrouter add work --model auto --opus anthropic/claude-opus-5
tabard openrouter set work --sonnet qwen/qwen3-coder                 # leaves the other tiers alone
pbpaste | tabard openrouter key work --key-stdin
```

`--model` sets every tier at once (`auto` is shorthand for `openrouter/auto`), and the per-tier
flags — `--opus`, `--sonnet`, `--haiku`, `--fable`, `--subagent` — override it. There is
deliberately **no `--key` flag**: a key on the command line ends up in your shell history and in
anyone's `ps` output, so it comes from `$OPENROUTER_API_KEY`, from `--key-stdin`, or from the
masked prompt.

Two things worth knowing:

- A new profile is a fresh config directory, so Claude Code still runs its first-run onboarding
  the first time you launch it. That is Claude Code's, not tabard's.
- The key sits in plaintext in `settings.json`, `chmod 0600` inside the `0700` profile directory —
  the same protection an OAuth token in the same directory gets. If a profile has both a saved
  Claude login and OpenRouter settings, the settings win; tabard says so when it notices, and
  `/logout` inside Claude Code clears the login if the two disagree.

The model list comes from OpenRouter at wizard time, filtered to models that can call tools —
Claude Code cannot work without those — plus the aliases and routers, which declare no parameters
and would otherwise be filtered out of their own defaults. If OpenRouter can't be reached, a small
built-in list is shown instead and any slug can still be set with a flag.

## Starting from another profile

A new profile can start with another one's setup instead of empty. `tabard add` (and `+ new profile`
in the picker) asks **Start from?** whenever there is something to copy:

- another profile with the same harness (Claude Code or pi);
- for pi, your own pi setup in `~/.pi/agent`;
- for Claude Code, your `~/.claude` if tabard has not adopted it yet.

```sh
tabard add job --from work        # Claude Code, starting from 'work'
tabard add local --pi --from pi   # pi, starting from ~/.pi/agent
```

The copy is a working setup, signed in to the same account from its first launch:

- **Claude Code:** `settings.json`, `CLAUDE.md`, `keybindings.json`, `hooks/`, `plugins/`, `commands/`,
  `agents/`, `skills/`, `output-styles/` and loose scripts; the login, from `.credentials.json` and,
  on macOS, the Keychain item Claude Code keeps it in; and from `.claude.json`, the account,
  onboarding, user-scope MCP servers and, per project, local-scope MCP servers, approved `.mcp.json`
  servers, allowed tools and folder trust.
- **pi:** `settings.json`, `auth.json`, `models.json`, `keybindings.json`, `mcp.json`, `AGENTS.md`,
  the system prompt files, `extensions/`, `skills/`, `prompts/` and `themes/`.

History, sessions, caches and usage stats stay behind. Paths in the copied JSON that named the old
profile, such as plugin install locations, are pointed at the new one. Copying an OpenRouter profile
into one that logs in with Anthropic drops the OpenRouter settings and key.

Two profiles copied from one login share it: Claude Code rotates OAuth tokens as it refreshes them,
so if one profile later says its login is invalid, `/login` there again.

## pi profiles

A profile can launch [pi](https://github.com/badlogic/pi-mono) instead of Claude Code. `tabard add`
asks which one a new profile should launch, or skip the question with a flag:

```sh
tabard add local --pi    # a pi profile; sign in with /login inside pi
tabard use local -- -c   # arguments after -- go to pi
```

A pi profile is still a directory under `~/.tabard/profiles/<name>`, handed to pi as
`PI_CODING_AGENT_DIR`, so its auth, settings and sessions stay separate from every other profile.
The picker and `tabard ls` show which harness each row launches, and for pi the provider and model
its `settings.json` starts with. Which profiles launch pi is saved in `~/.tabard/harnesses`, outside
every profile, so an agent cannot change what tabard launches next time.

`~/.claude` only ever points at Claude Code profiles: launching or switching to a pi profile leaves
it where it was, and `~/.pi/agent` is never touched. `tabard switch` to a pi profile instead sets
`PI_CODING_AGENT_DIR` for the shell it runs in; see [Behaviour](#behaviour). A pi profile can be [sandboxed](#sandboxed-profiles) too.

## Running something alongside

A profile can start a command when its agent launches and stop it when the agent exits — a local
model server for a pi profile that talks to one, say. Set it with `e` in the picker, under
**Run alongside**:

```
  Edit 'local' - pi

    Name            local
  > Run alongside   strata serve
    Wait for port   8080
```

The command runs through `/bin/sh` (`cmd.exe` on Windows) in the folder you launch from, with the
profile's `CLAUDE_CONFIG_DIR` or `PI_CODING_AGENT_DIR` and `TABARD_PROFILE` set. Its output goes to
`~/.tabard/logs/<name>.log`, because the terminal belongs to the agent. When the agent exits — or the
terminal closes — tabard sends it and everything it started SIGTERM, then SIGKILL after five
seconds. It ignores ^C, which is meant for the agent.

**Wait for port** holds the agent back until something accepts connections there — `8080` for
localhost, or `host:8080` — so a server that takes a while to load a model is ready before the agent
asks it anything. While it waits, the terminal shows a spinner, the time so far and the command's
latest line of output, and ^C gives up without launching. If the command
alongside exits before the port answers, tabard doesn't launch the agent and shows the end of the
log instead. The port can be set without a command, to wait on a server started some other way.

If the port already answers when the agent launches — the server was started by hand, or by
another session of the profile — tabard doesn't start the command at all and launches straight
away against what is there. Since it didn't start that server, it doesn't stop it either.

It only runs for launches through tabard: a bare `claude` or `pi` after `tabard switch` starts
nothing. The commands are kept in `~/.tabard/companions.json`, outside every profile, so a sandboxed
session cannot plant one that would run on the host.

## Sandboxed profiles

A Claude Code or pi profile can launch inside a sandbox that sees the current folder (the whole git
repository, when the folder is inside one) and its own profile, and nothing it could use to reach
the rest of your machine. There are two kinds, on macOS and Linux, and a profile uses whichever is
installed — srt if both are — unless you pick one:

- **srt**: Anthropic's [sandbox runtime](https://github.com/anthropics/sandbox-runtime)
  (`npm install -g @anthropic-ai/sandbox-runtime`), which runs the agent installed here under the
  operating system's own sandbox — Seatbelt on macOS, bubblewrap on Linux. It starts as fast as a
  direct launch and keeps nothing between launches.
- **sbx**: [Docker Sandboxes](https://docs.docker.com/ai/sandboxes/) (`brew install docker/tap/sbx`,
  then `sbx login`), a microVM per profile and folder that keeps what you install in it.

With neither installed, switching sandboxing on refuses and says what to install. In the picker,
`s` turns sandboxing on or off for the highlighted profile, and the editor's (`e`) Sandbox field
cycles through off and the kinds installed here. A `■` beside a name means it is on, and the `s` entry
in the legend shows the highlighted profile's setting (`■` on, `□` off). From a script or a shell:

```sh
tabard sandbox on work          # every launch of 'work' goes through a sandbox
tabard sandbox off work         # back to launching directly
tabard sandbox                  # which profiles are sandboxed, and how
tabard use work --no-sandbox    # just this once, either way round
tabard sandbox kind work sbx    # always a Docker sandbox, whatever else is installed
tabard sandbox allow work example.com '*.corp.dev'   # sites an srt sandbox may also reach
tabard sandbox image work my/dotnet:1   # make work's Docker sandboxes from another image
```

Either way the profile's directory is the agent's `CLAUDE_CONFIG_DIR` (or `PI_CODING_AGENT_DIR`),
the same as a direct launch, so login, history and settings are shared between the two, and the
folder and profile keep the paths they have here, which keeps the per-project entries in
`.claude.json` lining up. Inside a git repository the "folder" is the repository's root, so git
finds its `.git` from any subfolder, and the session starts in the folder you launched from. A
worktree's or submodule's `.git` file points somewhere else, and that git directory is included
too. A repository that cannot be (one rooted at your home directory, say) falls back to the folder
alone, with a warning.

What the sandbox can and cannot touch:

- **Read-only:** the profile's `settings.json`, `CLAUDE.md`, `hooks/`, `plugins/`, `commands/`,
  `agents/`, `skills/`, `output-styles/` and any loose script at the top of it. These either run
  code or instruct Claude in a later session, and a sandbox that could rewrite them could plant a
  hook that runs on your machine the next time the profile is launched directly. A missing
  `settings.json` is created empty first, because read-only only covers what exists. Changing a
  setting from inside the sandbox therefore does not stick — change it outside.
- **Read-only too:** the repository's `.git/hooks` and `.git/config`. Git runs hooks, and config can
  name programs (`core.hooksPath`, `core.fsmonitor`, aliases), so either would let a sandbox plant
  something that runs the next time you use git here. The cost is that git commands that write
  config fail inside the sandbox: `git push -u`, `git remote add`, a checkout that sets up
  tracking. Commit, branch and push work; set upstreams from outside.
- **Writable:** the current folder (or repository), and the rest of the profile — credentials, history and
  `.claude.json` — which Claude Code has to update as it runs.
- **The settings** — `~/.tabard/sandboxed` (on or off) and `~/.tabard/sandbox.json` (kind and
  sites) — live outside every profile, so a sandbox cannot switch itself off or loosen itself. For the same reason tabard refuses to sandbox a folder that contains `~/.tabard`,
  such as your home directory.

### srt

tabard writes srt a policy for each launch and runs the agent under it:

- **Files.** The agent can write only to the folder (or repository), its profile, and a temp folder
  of its own (`TMPDIR` points there), minus the read-only parts above. It can read the rest of the
  system — its own installation, your toolchains — but not other profiles, `~/.ssh`, `~/.gnupg`,
  `~/.aws`, `~/.azure`, `~/.config/gcloud`, `~/.config/gh`, `~/.kube`, `~/.docker`, `~/.netrc`,
  `~/.npmrc`, `~/.pypirc`, `~/.git-credentials`, or an unmanaged `~/.claude` or pi login. The macOS
  Keychain stays reachable, so a Keychain login works as it does directly; each item's own access
  control still applies.
- **Network.** Everything goes through srt's proxy, which lets through only what the agent needs —
  Anthropic for Claude Code; for pi, the endpoints in its `models.json` and the built-in providers it
  defaults to or is logged in to — plus common developer sites, the profile's allowed sites, and the
  port it [waits for](#running-something-alongside). The developer sites are the code hosts
  (GitHub, GitLab, Bitbucket) and the main package registries (npm, JSR, PyPI, NuGet, crates.io,
  Go's module proxy, RubyGems, Maven Central, Gradle, Packagist) along with their toolchain
  downloads. A refused site answers `403`.
- **The editor's Network screen** (`e`, then **Network**) lists every site the sandbox may reach and
  why: the agent's own (fixed — it cannot work without them), the ones you added, and the
  defaults. `a` adds sites — a host (`example.com`), a wildcard (`*.corp.dev`), or a host and port
  (`localhost:3000`) — `x` removes one you added, space blocks a default for this profile (or allows
  it again), and `r` puts every default back. `tabard sandbox allow` sets the added sites from a
  shell.
- **Local model servers** work unchanged: a `models.json` pointing at `http://127.0.0.1:8080/v1`, or
  a port to wait for, reaches that port here through the proxy, and no other local port.

Things to know:

- **Your git identity is yours** — the sandbox shares your home — but SSH keys are out of reach,
  so push over HTTPS (GitHub, GitLab and Bitbucket are allowed) or from outside.
- **Tools that write to your home** (npm's cache, pip's, cargo's) are refused there. Point them at
  the project or `$TMPDIR`, or install from outside.
- **The agent cannot listen on local ports** on macOS, so a dev server it starts will not come up.
- **srt is not supported on Windows** yet: its Windows support is alpha and runs the agent as a
  separate account set up with an admin prompt.

### Docker Sandboxes (sbx)

`tabard sandbox kind <name> sbx` launches a profile with `sbx run claude` instead. There is one
sandbox per profile and folder, named `tabard-<profile>-<folder>-<hash>`; launching again goes back
into it, with whatever was installed in it.

**Images.** sbx's default image has git, `gh`, python, uv, docker and the like, but no .NET or Node.
Rather than install a toolchain in every sandbox, install it once, save the sandbox with
`sbx template save <sandbox> <tag>`, and point the profile at it with `tabard sandbox image`. Any
image `sbx run -t` takes will do. The image is fixed when a sandbox is made, so choosing one makes
new sandboxes from then on and leaves the old ones for `sbx rm`. The choice lives in
`~/.tabard/images`, outside every profile.

Things to know:

- **Permission prompts stay on by default.** sbx's image always starts Claude Code with
  `--dangerously-skip-permissions`; tabard passes `--settings` with
  `disableBypassPermissionsMode` for the session so Claude Code still asks. To run without prompts,
  ask for it the way you would directly — `tabard use work -- --dangerously-skip-permissions` (or
  `--permission-mode bypassPermissions`) — and tabard leaves the setting out. Nothing is written
  to the profile, so direct launches are unaffected.
- **Your git identity comes along.** The sandbox has its own home, so tabard asks `git var` here
  what a commit in this folder would record (config, `includeIf`, `GIT_AUTHOR_*`, or the identity
  git makes up from your account) and passes it as `GIT_AUTHOR_*` and `GIT_COMMITTER_*` on every
  launch. Pushing still needs credentials inside: an
  SSH key in your agent (sbx forwards it), or `gh auth login` in the sandbox.
- **Log in once inside the sandbox.** On macOS a direct launch keeps its login in the Keychain,
  which the sandbox cannot read, so the first sandboxed launch of an Anthropic profile asks for
  `/login`. That login is written to `.credentials.json` in the profile and reused from then on.
  OpenRouter profiles carry their key in `settings.json` and need nothing.
- **sbx registers an MCP gateway** in the profile's `.claude.json` when a sandbox starts. It points
  at a host that only exists inside sandboxes, so tabard removes it again when the session ends.
- **Mounts are fixed when a sandbox is made.** A folder like `hooks/` added to the profile later is
  only read-only in sandboxes made after it existed, and renaming a profile leaves its old
  sandboxes pointing at the old path. tabard says so; `sbx ls` and `sbx rm` tidy them up.
- **The writable parts are still writable.** A sandbox can edit your project — including its own
  `.claude/settings.json` or `.mcp.json` — and the profile's `.claude.json`, which can declare MCP
  servers. Those take effect in any later session that opens them, sandboxed or not. Keeping a
  sandboxed profile sandboxed is the way to keep that inside the box.

#### pi in a Docker sandbox

sbx has no pi agent, so a sandboxed pi profile runs under sbx's `shell` agent with the profile's
directory as `PI_CODING_AGENT_DIR`. Its sandboxes come from a template tabard builds the first time:
sbx's shell image plus Node.js 22 and the pi version installed on your machine, saved as
`tabard-pi:<version>`. That first launch takes a few minutes and logs to
`~/.tabard/logs/sbx-pi-template.log`; later ones start straight from the template. Updating pi on
your machine means a new template, and new sandboxes, the next time; `sbx template ls` and
`sbx template rm` tidy up old ones.

Inside, the profile's `settings.json`, `models.json`, `keybindings.json`, `AGENTS.md`,
`SYSTEM.md`, `APPEND_SYSTEM.md`, `extensions/`, `skills/`, `prompts/`, `themes/`, `packages/` and
`bin/` are read-only, for the same reason as Claude Code's: extensions are code pi runs, and the
rest steer it. The extension, skill, prompt and theme folders are created empty first so a sandbox
cannot create them. `auth.json` and `sessions/` stay writable.

**Local model servers.** Inside a sandbox `127.0.0.1` is the sandbox, not your machine. If the
profile has a [port to wait for](#running-something-alongside) on this machine, tabard forwards
`127.0.0.1:<port>` inside the sandbox to the same port here, so a `models.json` pointing at
`http://127.0.0.1:8080/v1` works in both. Nothing else of your machine is reachable. The forward
goes through sbx's `host.docker.internal`, which sbx's network policy allows by default; under a
stricter policy, allow it with `sbx policy allow network localhost:<port>`.

### Other kinds of sandbox

Each kind sits behind one interface (`ISandbox`): which profiles are sandboxed, which kind, and what
a launch may touch are tabard's, and how the agent gets isolated is the sandbox's. Another kind can
be added beside srt and sbx without touching the rest.

## Other ways to install

The NuGet package id has to sit under the reserved `Wivuu.*` prefix; the command doesn't, which is
why `dotnet tool install -g Wivuu.Tabard` gives you a plain `tabard`.

To upgrade or remove what you installed above:

```sh
curl -fsSL https://raw.githubusercontent.com/wivuu/wivuu.tabard/master/install.sh | sh  # upgrade
rm ~/.local/bin/tabard                                                                 # remove
brew upgrade tabard  ;  brew uninstall tabard
dotnet tool update -g Wivuu.Tabard
dotnet tool uninstall -g Wivuu.Tabard
```

The install scripts take a few options, though `curl | sh` and `irm | iex` both need help passing
them — `sh -s --` for the former, an explicit script block for the latter:

```sh
curl -fsSL https://raw.githubusercontent.com/wivuu/wivuu.tabard/master/install.sh | sh -s -- --dir ~/bin
```

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/wivuu/wivuu.tabard/master/install.ps1))) -InstallDir C:\bin
```

`--version`/`-Version` pins a release instead of taking the latest, `--dir`/`-InstallDir` picks the
directory, `--force`/`-Force` installs even when Homebrew or `dotnet tool` owns the `tabard` already
on your PATH, and `-NoPath` leaves the Windows user PATH alone. Each has an environment variable
equivalent (`TABARD_VERSION`, `TABARD_INSTALL_DIR`, `TABARD_FORCE`) for the piped forms.

For no runtime dependency and no package manager, grab a native binary for your platform from
the [latest release](https://github.com/wivuu/wivuu.tabard/releases/latest) — `linux-x64`,
`linux-arm64`, `osx-arm64`, `osx-x64` and `win-x64` are published with a `SHA256SUMS.txt` — and
drop it on your PATH. This is the same binary Homebrew installs.

From a checkout instead:

```sh
dotnet pack src/Wivuu.Tabard.CLI -c Release
dotnet tool install -g --add-source ./nupkg Wivuu.Tabard
```

`dotnet tool install` takes a package id, not a directory, so the local package feed
(`--add-source ./nupkg`) is what makes installing from source work — and `dotnet tool update` needs
the same `--add-source` to find it again. `RollForward` is `Major`, so any runtime from .NET 10 up
will run it.

Or build the native binary yourself and drop it on your PATH:

```sh
dotnet publish src/Wivuu.Tabard.CLI -c Release -r osx-arm64 -f net11.0   # or linux-x64, win-x64
```

`PublishAot` turns on whenever a RID is given, so this produces a single ~2.4 MB native
executable. It stays off otherwise, which is what keeps `dotnet pack` producing a portable
tool package.

## Notes

- `CLAUDE_CONFIG_DIR` is always passed fully expanded. A `~` left in that value has been written
  literally by some versions, stranding credentials in a `~` folder under the working directory.
- On Windows, real symlinks need Developer Mode or elevation, so tabard falls back to a directory
  junction (`mklink /J`), which doesn't. Files have no junction equivalent, so `~/.claude.json`
  linking may fail there — tabard warns and carries on. Until Developer Mode is on, the first
  bare `claude` to run — the desktop app or an IDE extension, too — finds the path empty and
  creates a real `~/.claude.json` of its own, which tabard will not replace once links work. Rename
  it aside and the next launch links it; moving it into the profile would overwrite the profile's
  own copy.
- Profile directories are `chmod 0700` on Unix, and a `settings.json` tabard writes is `0600`.
- Deleting a profile removes the directory first and drops the links only once that has worked, so
  a delete that fails part-way can't leave you with no `~/.claude` at all. If the profile you
  deleted was the linked one, `~/.claude` is repointed at a survivor.
- `~/.claude` and `~/.claude.json` are only ever replaced when they are links into
  `~/.tabard/profiles`. A real directory, or a link aimed anywhere else, is yours — tabard leaves it
  alone and says so on every launch, until you move it aside or run `tabard link off` to keep it.
- `~/.claude.json` is linked into the chosen profile even before that file exists. The dangling
  link is deliberate: Claude Code creates the file the first time it writes, and it lands inside
  the profile rather than being shared.
- If `~/.claude` holds a `claude migrate-installer` install (a `local/` directory that
  `~/.local/bin/claude` points into) and the profile you're switching to doesn't, tabard leaves the
  link where it is rather than breaking the `claude` command. The session still gets the right
  profile through `CLAUDE_CONFIG_DIR`.

## Contributing

Building, testing, CI and the release process are documented in
[CONTRIBUTING.md](CONTRIBUTING.md).
