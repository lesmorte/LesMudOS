# A game in its own repository: the overlay contract

The engine repository (this one, public, MIT) holds the driver, the standard library (`/std`, `/secure`, `/channels`) and a small demo world. A game keeps its world in a repository of its own, public or private, under its own terms, and runs on an exact version of the engine. The driver needs no change for this: it loads whatever is in the tree's `mudlib/`. The first game built this way is Legends of Hollowmere, whose repository is private.

## What a game repository contains

The same relative paths as an assembled tree, so that a file has one path everywhere:

| Path | What |
|---|---|
| `ENGINE_VERSION` | One engine commit id (or tag) of this repository, the only engine the game runs on. Lines starting with `#` are comments. No git submodule. |
| `mudlib/world/config.cs` | The world configuration (below). |
| `mudlib/domains/...` | The world: rooms, people, creatures, items. |
| `mudlib/classes`, `mudlib/skills` | Callings and classes, skills, spells and traits (`/std/pclass`, `/std/skill`, `/std/trait`). A world may have none: the login then skips the choice of a calling. |
| `mudlib/factions`, `mudlib/events`, `mudlib/crafting`, `mudlib/recipes` | Optional game data the daemons read when it is there: factions, the event catalogue and place names of the Chronicle, crafting materials and numbers, recipes. |
| `tests/` | The game's own suites. They sit beside the engine's in the assembled tree and import the engine's `smoke_test` (the test client) and `testlib` (helpers); its own lint imports the engine's `lint_area` and adds checks (`lint_area.main(extra=[...])`). |
| `docs/`, `web/`, `clients/` | Anything else the game wants beside the engine's files: its documents, a website, a client package. |
| `tools/assemble.sh` | Builds the tree (below). Hollowmere's is a good model. |
| `deploy/` | Its own deploy scripts, which assemble the tree and run this repository's `deploy/setup-droplet.sh` from it with `SOURCE_TREE` (docs/DEPLOY.md, section 11). |

Nothing of the game goes into `src/`, `mudlib/std`, `mudlib/secure` or `mudlib/channels`. A change the game needs there is a change to the engine: make it here, generically, and move the game's `ENGINE_VERSION` to it.

## Assembling

`tools/assemble.sh [DEST]` in the game repository:

1. takes the engine's tracked files at exactly `ENGINE_VERSION` (`git archive`, from a local clone given by `ENGINE_PATH`, or from the public URL);
2. removes every path listed in the engine's `DEMO_WORLD` (the Town, `mudlib/world`, `mudlib/classes`, `mudlib/skills`) and keeps them under `tests/fixtures/demo-world/`, where the engine's suites find the Town (`smoke_test.copy_mudlib` lays it into their temporary mudlib);
3. copies the game's tracked files in; **any file that already exists is an error** and nothing is written: a game never shadows an engine file silently (rename the game's file);
4. writes `.assembled` (the engine and game commits) and replaces DEST only if DEST is such a tree. The same inputs give the same tree.

Then, in DEST: `dotnet build`, the suites, `dotnet run --project src/LesMudOS.Driver -- --mudlib mudlib`, or the deploy script.

## The world configuration

The engine names no room, person or place of any world. What it needs to know of the world it reads from one object, `/world/config`, which the game supplies and which inherits `/std/world`. The engine reads it only through `/secure/world`: `QueryConfig()` is `/world/config`, or `/std/world` with neutral defaults if there is none or it does not compile (a new player then starts in the Void). Only a level 10 wizard can change `/world`.

```csharp
// @inherit /std/world
public class WorldConfig : World
{
    public override void Create()
    {
        GameName = "the LesMudOS demo world";    // "Welcome to {GameName}." at connect
        WorldName = "the Town";                  // the Chronicle's titles, the calling prompt, default history text
        StartRoom = "/domains/town/square";
        Preload = new List<string> { "/domains/town/square" };
    }
}
```

| Setting | Default | Read by |
|---|---|---|
| `GameName`, `WorldName` | "a LesMudOS world", "the world" | login; the Chronicle ("The Chronicle of {WorldName}", firsts, records), the ledger, events' default region and texts |
| `StartRoom` | `/std/void` | new characters, a lost room, the workshop's way out (`/std/player`) |
| `RespawnRoom`, `RespawnText` | the start room; a plain line (`{lost}` = the fee, `{room}` = the short description of the room where they fell, where the corpse lies with their belongings) | death (`/std/adventurer`) |
| `VoidExit` | the start room | the Void's way out (`/std/void`) |
| `Preload` | none | rooms loaded at boot, after the engine's daemons (`/secure/master`) |
| `Guidepost` | "" (none) | the path of an object of the world that answers `Welcome()`, `Hint()` and `Help()` with the words that send a newcomer to their first work (after the first look, under "You have no quests.", `help start`) |
| `HallName` | "Hall of Legends" | the Chronicle's hall of the greatest names |
| `Months` (12), `YearEnd` | "the First Month" ...; "the Turning" | the Chronicle's calendar |
| `RenownTitles` (9), `RenownSentences` (9) | generic | the titles Renown gives; the score sheet |
| `LostPropertyText` | a plain line | lost property handed back at login |
| `HelpRanks`, `HelpLight` | "" | the world's paragraph of `help ranks` (where the trainers are) and line of `help light` (who sells light) |
| `LegacyQuestGivers` | none | quests given before the quest journal existed (old saves only) |
| `WorkroomTemplate` | `/std/workroom_template.txt` (neutral) | the text file a wizard's workroom is made from, once (`/std/player`; BUILDING.md, "Your workroom"): `$NAME$` the wizard's name, `$HOME$` their home, `$OUT$` the start room |

A new setting is a field of `/std/world` with a neutral default and a `Query` method (read-only by name, so sandbox code may read it too), read through `/secure/world`; a world that does not set it keeps working. Tests change settings in their temporary mudlib with `smoke_test.set_world(mudlib, StartRoom="...")`, and `smoke_test.use_town(mudlib)` makes the demo Town the world of an engine suite whatever game the tree holds.

## Trusted trees

Code under `/std`, `/secure`, `/domains`, `/classes`, `/skills` and `/events` is the real game: the daemons accept reports (kills, finds, renown, events) only from programs there, never from a wizard's sandbox (`/wiz`). A game's files belong in those trees.

## Upgrading the engine under a game

1. Change `ENGINE_VERSION` to the new engine commit.
2. Run the game's tests in an assembled tree (Hollowmere: `tools/test.sh`).
3. Commit, and deploy as usual. Going back is the same with the old commit.

## Secrets

A game may hide things from players: hidden classes, hidden places, secret societies, the twists of quests. Hidden content never goes into the engine repository, not even its name in a comment or a test: the engine's code speaks of "a hidden class", "the giver", "a hidden faction". Hollowmere's `tools/check-public.sh` checks the engine's current files for every hidden name it knows before an engine change is pushed.

The summons roll of a hidden class counts only creatures whose level is within a window that ends at `TopOrdinaryLevel` (`/secure/hidden`) from below: the highest level of an ordinary creature that is not a boss. It is 11 now; a game that adds a higher ordinary creature raises the constant with the content, and a game's test reads its creature files against it.
