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
| `mudlib/factions`, `mudlib/events`, `mudlib/crafting`, `mudlib/recipes` | Optional game data the daemons read when it is there: factions (docs/BUILDING.md, "Factions and standing"), the event catalogue and place names of the Chronicle, crafting materials and numbers, recipes. |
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
| `CraftMarks` | "" (none) | the path of a program told of every finished craft, which may answer with a maker's mark for it (`/secure/crafting`; BUILDING.md, "A maker's mark") |
| `XpTable`, `XpTableVersion`, `PreviousXpTable`, `XpRescaleText` | empty (the engine's table), 1, empty, a plain line | the experience needed for each level, and the one rescale of existing characters (below) |
| `LevelHeal` | `"full"` | what reaching a level does to Vitality: `"full"` or `"next_half"` (below) |
| `DiscoveryXpShare` | 0 (off) | experience for discoveries: the most one may pay, as a share of what the character's present level costs (below) |

### A world's own levels

`XpTable` is nine whole numbers, rising: the experience in all to reach levels 2 to 10 (at an experience modifier of 1). Left empty, the engine's table is used, and so it is for anything that does not have nine rising numbers. Past level 10 the engine's curve through the level 10 number stays. Everything that reads the table (the next level in `xp` and `score`, the level-up check, `setlevel`) uses the world's.

```csharp
XpTable = new int[] { 200, 600, 1300, 2400, 5400, 12000, 21700, 34100, 49300 };
XpTableVersion = 2;
PreviousXpTable = new int[] { 100, 300, 600, 1000, 5400, 12000, 21700, 34100, 49300 };
```

A character saves the version their experience was last reckoned under (a save from before versions counts as 0). At login, if that is lower than `XpTableVersion` and `PreviousXpTable` is given, the character keeps their level and the same share of the way to the next one on the new table: the new experience is the new floor of their level plus the share of the new span, where the share is the old experience's place between the old floors. Each floor is multiplied by the character's own experience modifier, the result is rounded half away from zero, and it is kept inside the level, so nobody gains or loses a level. A level whose two floors are the same in both tables is left alone, as is a character with no experience. The character is told `XpRescaleText` once, and the version is saved, so it never happens twice; a character made under the current version is only marked. With no `PreviousXpTable` nobody is rescaled.

`LevelHeal = "next_half"` changes what a level does to Vitality, after the maximum has risen: below half the new maximum it becomes half, rounded up; at or above half it becomes the maximum. It is applied once for each award of experience, after the last level gained, even if the award gives several. Endurance and Focus are not touched (as with `"full"`). The level-up message then says "You feel stronger, and your wounds trouble you less." where `"full"` says "fully healed". Test it with `tests/world_levels_test.py`.

### Experience for discoveries

An event type of the catalogue (`/events/GROUP.cs`) may carry `xp=N`. The event service then pays N experience to each character it credits, once for each subject (a place, a recipe), when the world sets `DiscoveryXpShare`. The payment is never more than that share of what the character's present level costs: with `0.05`, a level that takes 400 experience caps it at 20. `xp` cannot be combined with `once=no`. Characters credited before the field was added are not paid afterwards, and wizards are paid nothing.

The crafting daemon reports `craft.first_make` (subject: the recipe's id) at every successful craft if the catalogue has that event type; a type named for the recipe's discovery level, such as `craft.first_make_rare`, is used instead where there is one.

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
