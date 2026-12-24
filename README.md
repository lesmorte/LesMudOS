# LesMudOS

An LPmud-style game driver in C#, with C# as the mudlib language, and the standard library a game is built on.

The driver is small and knows nothing about the game. The world is a directory of `.cs` files (the *mudlib*) that are compiled on demand with Roslyn, one object per file, and can be edited and reloaded while players are connected. The mudlib's `/std` and `/secure` are a generic RPG library: rooms, items, living things and players, event-timed combat, attributes, callings and skill ranks, quests and a quest journal, shops, crafting and gathering, light and darkness, search and hidden things, sneaking, factions and renown, a permanent Chronicle of the world's history, communication and channels, GMCP, a wizard sandbox with a publishing review, a login throttle and the daemons behind them.

This repository holds the engine and a **small demo world** (the Town: a square, a tavern, a cat and a lantern, one calling and one skill), so that it boots, passes its tests and shows how a world is built. A real game lives in its own repository and is laid on top of the engine (below, and [docs/GAMES.md](docs/GAMES.md)). The first such game is Legends of Hollowmere (legendsofhollowmere.com), whose repository is private.

**Status.** One game runs on it in production. The driver, the library and the deploy scripts are the engine's; see [Limitations](#limitations-to-know-about).

- [Design](docs/DESIGN.md), [Driver API reference](docs/DRIVER_API.md), [The wizard sandbox](docs/SANDBOX.md), [Publishing](docs/PUBLISHING.md)
- [Game systems](docs/GAME_SYSTEMS.md), [Combat timing](docs/COMBAT_TIMING.md), [Builder's guide](docs/BUILDING.md)
- [A game in its own repository](docs/GAMES.md), [Deploying to a droplet](docs/DEPLOY.md), [Licensing](LICENSING.md)

## Quick start: the demo world

Requires the .NET 10 SDK.

```
dotnet build
dotnet run --project src/LesMudOS.Driver -- --mudlib mudlib --port 4000
```

Then, from another terminal:

```
telnet localhost 4000
```

```
Welcome to the LesMudOS demo world.

By what name are you known? keith
Creating a new account for Keith.
Choose a password (at least 8 characters):
Type it again:
Account created.

Before you set out, choose your calling. Each is a way of facing the dangers of the Town:

  Adventurer: Anyone who has left home to see what is out there.

Your calling: adventurer
Town Square
Cobblestones spread out around a dry fountain. A tavern door stands open to the north.
Obvious exits: north
A brass lantern is here.
> get lantern
> light lantern
You light the lantern. It will not last long.
> north
The Compiled Griffin
> pet cat
The cat purrs like a small engine.
> breathe
```

The demo world is these files, and nothing in the engine depends on them (DEMO_WORLD lists them):

| File | What it shows |
|---|---|
| `mudlib/world/config.cs` | The world configuration: the game's name, the start room and the other settings the engine reads from a world |
| `mudlib/domains/town/square.cs`, `tavern.cs` | Rooms and exits |
| `mudlib/domains/town/lantern.cs`, `cat.cs` | An item with its own verbs and a timer; a thing with a heartbeat |
| `mudlib/classes/adventurer.cs` | A calling (with none, the engine skips the choice) |
| `mudlib/skills/second_wind.cs` | A skill with a command word and ranks |

### Become a wizard

New players are wizard level 0 and have no wizard commands. The first level-10 wizard is created with a secret that you give the driver in an environment variable:

```
LESMUDOS_ADMIN_SECRET='pick something long' dotnet run --project src/LesMudOS.Driver -- --mudlib mudlib --port 4000
```

(PowerShell: `$env:LESMUDOS_ADMIN_SECRET = 'pick something long'` on its own line first.) Then, in the game:

```
> promote pick something long
```

This works only while no level-10 wizard exists, and stops working after five wrong guesses until the driver is restarted. After that, wizards promote each other with `promote <player> <level>`, up to their own level. Levels are stored in `save/secure/wizlist.json`.

| Level | Commands |
|---|---|
| 1 | `promote`, `wizards`, `mudstat`, `goto`, `stat`, `pwd`, `cd`, `list`, `cat` (browse and read the whole mudlib), and in your own home `/wiz/<you>`: `mkdir`, `edit` (line editor), `copy`, `move`, `rename`, `delete`, `rmdir`, `update`, `clone` |
| 3 | `clone` outside your home |
| 5 | `update`, `mkdir`, `edit`, `copy`, `move`, `rename`, `delete`, `rmdir` outside your home and inside other wizards' homes (level 10 for files under `/secure`, `/std` and `/channels`, and for `/wiz` itself and the home directories) |
| 10 | `shutdown` |

Every wizard has a home directory `/wiz/<name>` (your name in lower case). The game creates it when you become a wizard and tells you where it is. `~` stands for it in any path (`cd ~`, `list ~/rooms`, `edit ~/rooms/hall`), and `cd` with no argument goes there. Other wizards can read your home but, below level 5, not change it. Wizards write code that runs on the server, so promote only people you trust (see [Design](docs/DESIGN.md) section 8).

### Build your own area

As any wizard, in the game:

```
> cd
/wiz/yourname
> mkdir rooms
> edit rooms/hall
```

Type `a`, paste a room (for example the one in [docs/BUILDING.md](docs/BUILDING.md)), end with a line containing only `.`, then `x`. Then:

```
> update ~/rooms/hall
> goto ~/rooms/hall
```

Make an item the same way in `~/items/`, `clone ~/items/gem` to try it, and point an exit at `/wiz/yourname/rooms/hall` from your room to link them. `delete`, `copy`, `move`, `rename` and `rmdir` work as well, inside your home, at any wizard level.

### Create a file from inside the game

```
> cd /domains
> mkdir lab
> cd lab
> edit widget
New file /domains/lab/widget.cs.
:a
```

Paste the source, finish with a line containing only `.`, then `x` to save and leave. `update widget` compiles it and `clone widget` makes one. Type `h` in the editor for its commands.

### Try a live update

As a wizard of level 5 or more, edit `mudlib/domains/town/square.cs` (change the description), then in the game:

```
> update /domains/town/square
Recompiled /domains/town/square; 1 program(s) invalidated: /domains/town/square
Replaced /domains/town/square; moved 1 occupant(s) back in.
> look
```

Introduce a syntax error and update again: the error comes back with file and line, and the room you are standing in is untouched.

## A game on top of the engine

A game keeps its world in its own repository: its rooms and people under `mudlib/domains`, its callings and skills, its `mudlib/world/config.cs`, its documents, tests, website and deploy scripts. It names the exact engine commit it runs on in one file, `ENGINE_VERSION`, and a script assembles the two into one tree (the engine at that commit, without the demo world, with the game's files laid in; a game file may never overwrite an engine file). The driver then runs that tree like this one. The contract, the world configuration and how the tests fit are in [docs/GAMES.md](docs/GAMES.md).

## What a mudlib file looks like

```csharp
// @inherit /std/item

public class Lantern : Item
{
    private bool lit;

    public override void Create()
    {
        Name = "lantern";
        LongDesc = "A dented brass lantern. You could light it.";
    }

    public override void Init() => AddAction("light", CmdLight);

    private bool CmdLight(string args)
    {
        if (!Id(args)) { NotifyFail("Light what?"); return false; }
        lit = true;
        CallOut(BurnOut, 20);
        Write("You light the lantern.\n");
        return true;
    }

    private void BurnOut() => lit = false;
}
```

## Repository layout

| Path | What it is |
|---|---|
| `src/LesMudOS.Api` | The contract between driver and mudlib: `MudObject`, `ObjectRef`, the efuns |
| `src/LesMudOS.Driver` | The driver: compiler and sandbox, object table, scheduler, network, persistence, the browser client's bridge listener |
| `mudlib/secure` | The master object (every policy decision), login, the wizard registry, and the daemons: the Chronicle, renown, events, finds, hidden classes, crafting, light, search, sneak, ranks, tags, communication and channels, GMCP, the roster, the publication register, the login throttle, `/secure/world` |
| `mudlib/std` | The standard objects: thing, item, room, living, npc, monster, player, weapons, armour, consumables, corpses, shops, trainers, quests, crafting, factions, `/std/world` (the world configuration's defaults) |
| `mudlib/channels` | The wizard and sysop channels |
| `mudlib/wiz` | Wizards' homes: on a server only, never in a repository (`README.md` explains them) |
| `mudlib/domains/town`, `mudlib/world`, `mudlib/classes`, `mudlib/skills` | The demo world |
| `tests` | The engine's suites (below), the shared test client `smoke_test.py` and helpers `testlib.py`, the lint, the red-team suites |
| `deploy` | Setting up and updating a droplet (docs/DEPLOY.md) |

## Tests

After `dotnet build`, from the repository root, one suite at a time (each starts its own driver on a temporary copy of the mudlib; `LESMUDOS_TEST_PORT` chooses the port):

```
python3 tests/load_check.py            every file under mudlib/domains loads (and /world/config)
python3 tests/lint_area.py             the lint: exits, doors, tags, light, colour tags ... without running the game
python3 tests/smoke_test.py            the driver and the Town: movement, verbs, call-outs, persistence, wizards, editing, live update, the sandbox
python3 tests/sandbox_test.py          the wizard sandbox and publishing, attacked
python3 tests/redteam/run_all.py       red-team suites of the sandbox
python3 tests/redteam2/run_all.py
python3 tests/net_test.py              network limits;  throttle_test.py  the login throttle
python3 tests/takeover_test.py         logging in again as a character who is online;  return_test.py  where a login begins
python3 tests/comm_test.py             say, tell, shout, channels;  who_test.py  who and visibility
python3 tests/ansi_test.py             colour and command highlighting
python3 tests/control_test.py          the control rule and saving throws;  effects_test.py  binding effects
python3 tests/picker_test.py           the picker: numbered lists for shops and trainers, confirmation, client data, trust
python3 tests/maze_test.py             mazes: rooms made from a maze file's grid, drawn or generated, with no file of their own, and the lint's maze checks
python3 tests/reaction_test.py         reactions: skills used off the combat clock, their wait and the shared lock, creatures' reactions, the lint's check
python3 tests/world_levels_test.py     a world's own experience table, the one rescale by version, and the next_half level-up heal
python3 tests/help_test.py              help for every skill, spell and trait of a character, hidden classes kept secret, the topics reactions and choices
python3 tests/resource_mods_test.py     percentages on the maximum and the regeneration of Vitality, Endurance and Focus, from traits and timed effects
```

`control_test` and `effects_test` drive characters of a game's callings (a warrior, a mage and its bolt): on the demo world alone they say SKIPPED and pass; they run in a game's assembled tree. (Giving them callings of their own is still to do.)

These suites need only the engine and the demo Town, and run unchanged in a game's assembled tree (the Town is kept there for them, under `tests/fixtures/demo-world`). A game's own suites import `smoke_test` and `testlib` from the engine.

## Deploying

[docs/DEPLOY.md](docs/DEPLOY.md): one script sets up an Ubuntu droplet (the driver built with its own runtime, a systemd service under its own user, the firewall, nightly backups of the saves and the wizards' homes) and updates it later. It installs this repository, or (with `SOURCE_TREE`) a game's assembled tree.

## Limitations to know about

- The sandbox is a guard rail for trusted builders, not a security boundary. Do not give mudlib write access to people you would not give a shell account.
- Telnet is plain text, so passwords cross the network unencrypted. A wizard's password is what stands between an attacker and `edit`, which writes code onto the server. Until there is TLS, do not let wizards log in over a network you do not trust.
- With in-game editing, the mudlib directory must be writable by the driver. The sample systemd unit keeps it read-only; add it to `ReadWritePaths` if you want `edit`, `mkdir`, `copy`, `move`, `rename`, `delete` and `rmdir` to work there. `delete` and `rmdir` cannot be undone, so keep the mudlib in version control.

The full list is in [DESIGN.md](docs/DESIGN.md#13-proof-of-concept-status).

## License

The engine is under the MIT license: see [LICENSE](LICENSE) and [LICENSING.md](LICENSING.md). Games built on it have their own terms.
