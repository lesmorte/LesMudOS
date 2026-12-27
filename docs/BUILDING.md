# Builder's guide

How to add rooms, creatures, shops and items to the game. Every template below is real code: `tests/area_test.py` extracts the blocks whose first line is `// File: <path>.cs`, writes them into a test mudlib under `/domains/example`, loads them in the driver and plays with them. If a template here stops compiling, that test fails.

Every wizard may build in their own home directory `/wiz/<name>` (see "Where your files go" below) at any level: `edit`, `update`, `clone` and `goto` work there from level 1, and `home` takes you to your own workroom there ("Your workroom" below). Your home is your workshop: what you build and run there cannot touch the real game (see "Your workshop" below), and your work reaches the game when another wizard approves it ("Publishing your work"). Outside `/wiz` you need level 10 to edit or `update` anything; level 3 to `clone` in the real game, level 1 for `goto` and `stat`. See [GAME_SYSTEMS.md](GAME_SYSTEMS.md) for the rules and numbers behind the classes, [SANDBOX.md](SANDBOX.md) for the sandbox and [PUBLISHING.md](PUBLISHING.md) for the reviewer's side.

## Where your files go

Every wizard has a home directory, `/wiz/<yourname>` (your name in lower case), made for you when you became a wizard. In every command, `~` at the start of a path means your home, and `cd` with no argument goes there:

```
cd                       go home: /wiz/yourname
mkdir ~/rooms            make directories for your rooms and items
mkdir ~/obj
edit ~/rooms/hall        create or change a file (the line editor; "h" for help)
update ~/rooms/hall      compile it; goto ~/rooms/hall walks in
clone ~/obj/gem          make an item to try
copy ~/rooms/hall ~/rooms/hall2     also: move, rename, delete (asks first), rmdir
```

You control everything under your home at any wizard level. Other wizards can read it, and wizards of level 5 or more can change it. The home directory itself and `/wiz` can be removed or renamed only by a level-10 wizard. An exit in one of your rooms names a path like any other: `Exits["north"] = "/wiz/yourname/rooms/hall";`.

The mudlib project excludes `wiz/**` from `dotnet build`, so the rule that class names are unique across the whole mudlib (checklist item 3) is not checked for your files until you submit them; a compile error in them shows when you `update` them.

### Your workshop

Your home is a sandbox. Walk into one of your rooms (`goto ~/rooms/hall`, or an exit) and you are in your workshop:

```
You step into the workshop. Nothing that happens here will follow you out.
```

From that moment your character is saved as it was and not saved again until you leave. Inside, anything goes: give yourself a thousand levels, a fortune, a sword that kills in one blow, die, try your quests. `score` shows `[in the workshop: nothing here is saved]`. Leave by walking out, by `goto` to a real room, by dying, by quitting or losing your connection: you come back exactly as you walked in, with what you carried then, and are told so in one line:

```
You leave the workshop as you entered it.
```

The rules, each refused in one line when you meet it:

- Only wizards can enter. Players cannot be brought in, by an exit, by your code or by anything else.
- Nothing made in the workshop can leave it: not dropped in a real room, not given, not carried out (it is gone when you are restored). That includes real things your code clones there: a goblin from `/domains` cloned by your room is a workshop goblin, and its corpse and loot are workshop things. `stat` marks them `Sandbox object`.
- Real things you carried in cannot be set down inside ("Real things cannot be set down in the workshop; they leave with you").
- Your code reaches only the workshop: it can read anything (`Query...`, `Short`, `Long`), but it cannot change, move, hurt, heal, pay, tell or bind a verb on anyone or anything outside, and the history (Chronicle, Renown, rumours) never hears of it. Calls that would are refused silently: the call returns null.
- In the workshop `clone` works on any file at any level (`clone /domains/hollow/mob/goblin` to fight a real goblin's copy). Out in the real game you cannot clone your own home's code at all.
- Change your password outside the workshop: nothing done inside is saved.

Wizards of any level make no history anywhere: no Renown, no Chronicle entries or firsts.

### Your workroom

Every wizard has a room of their own, `~/workroom.cs` (`/wiz/<yourname>/workroom.cs`), and `home` takes you there from anywhere:

```
home                     go to your workroom (you step into the workshop, as by goto)
read note                in the workroom: what it is and how to change it
edit ~/workroom          change it in the line editor
update ~/workroom        load your change; you stay in the room and see it at once
out                      leave by its door (or goto any room of the game)
```

The workroom is made for you from a template when you become a wizard, and, for a wizard who has none (one made before workrooms existed, or one who deleted it), at the next login or `home`. Nothing ever writes over it once it is there: it is yours to change, and it is a first lesson too, since every line of the template is commented with what it does. Delete it and `home` makes a fresh one. If your change does not compile, `home` says so, shows the compiler's errors as `update` does, and leaves you where you are; a room still loaded from before keeps working until an `update` that compiles replaces it.

`home` is your own command, like `goto`: you enter the workshop by the same door, with the same checkpoint, and every rule above holds (what you carry, what you make there, how you come out). It is refused in a fight. It takes no name: to visit another wizard's workshop, `goto` one of its rooms (`goto /wiz/<name>/workroom`), where their code's text is marked as theirs. Players do not have the command.

The file is written by the engine, from your character's own name, into your own home and nowhere else; a name that is not plain letters a to z gets no workroom (write a room of your own and `goto` it). A game gives its wizards its own template with the world setting `WorkroomTemplate` (docs/GAMES.md): a text file in which `$NAME$` is the wizard's name, `$HOME$` their home directory and `$OUT$` the world's start room. The engine's own is `/std/workroom_template.txt`.

### Publishing your work

When an area is ready, ask for it to be published:

```
submit ~/glade : a quiet glade east of the village      the directory goes to /domains/glade
submit ~/glade to /domains/eastglade                     or name the destination (one name below /domains)
submissions                                              your requests and what happened to them
submission 3                                             one in full, with every file's fingerprint
withdraw 3                                               take it back while it waits
```

Write the paths in your files as paths in your home (`/wiz/yourname/glade/inner`): approval rewrites every one of them to the destination. A request is refused at once if a file does not compile, names any other path under `/wiz`, uses a class name the mudlib already has, or has a name that is not lower-case letters, digits and `_` (`.cs` files only). The request keeps its own copy of the files: that copy is what the reviewer reads and what is published, so you may go on working in the directory meanwhile (to publish the newer version, submit again: a new request for the same directory replaces the one waiting). Files must hold only printable characters, tabs and line ends. Any one wizard of level 5 or higher other than you decides; you are told either way, with the reason for a rejection. Your files stay in your home: change them and submit again to publish an update, which goes to the same place. Players reach a published area once a real room has an exit to it, which a level 10 wizard adds.

## The checklist

1. **File name.** Lower-case `snake_case`, ending in `.cs`: `goblin_guard.cs`. The mudlib path is the file name without `.cs`: `/domains/hollow/mob/goblin_guard`. Use the folders of the area: `village/` and `cellars/` for rooms, `npc/` for peaceful people and shopkeepers, `mob/` for monsters, `obj/` for items.
2. **One class per file.** One public class that derives (directly or through its base) from `MudObject`. Other helper types in the file must not.
3. **Class names are unique across the whole mudlib** (the mudlib is also compiled as one project to check it). Prefix them with your area if in doubt: `HollowGoblinGuard`.
4. **The `// @inherit` line.** The first line of the file names the base file: `// @inherit /std/room`, `/std/npc`, `/std/patrol`, `/std/node`, `/std/find` (hidden treasure), `/std/shopkeeper`, `/std/monster`, `/std/weapon`, `/std/armor`, `/std/consumable`, `/std/coins`, `/std/item` (keys and plain things). The class then derives from the class in that file: `public class GoblinGuard : Monster`.
5. **Set everything in `Create()`.** No constructors with arguments. Names of rooms, fields and helpers are all in the templates.
6. **Sandbox limits.** Mudlib code may use `System`, `System.Collections.Generic`, `System.Linq`, `System.Text` and the mudlib's own types. It cannot use files, threads, reflection, `typeof`, `GetType()`, `async`, `goto`, `lock`, `Console`, `Environment`. An error shows up when the file loads. A runaway loop is stopped by the evaluation-cost limit.
7. **Exits name rooms by path**, without `.cs`: `Exits["north"] = "/domains/hollow/village/gate";`. Any single word works as a direction (`up`, `down`, `west`); one-letter abbreviations are added automatically. If the destination file does not exist yet, players are told the way is not open yet.
8. **Say things the way the setting does.** Long descriptions are plain text apart from the colour tags described in the next section; give a creature a `Name` for speech and `ShortDesc` with its article ("a large rat") for room lists and fights.
9. **Tag the commands.** Wherever your text tells the player something to type, wrap it in `{cmd}` ... `{/}`. See the next section.
10. **Test it in the game.** See the last section.

## Colour and command highlighting

Text that reaches a player can carry tags in braces. Write them in ordinary strings. The player's body turns them into ANSI colour when the player has colour on (the default) and removes them when it is off, so you never need to care which.

| Tag | Meaning | Rendered as |
|---|---|---|
| `{cmd}` ... `{/}` | something the player can type | bold bright cyan (`ESC[1;96m`) |
| `{title}` ... `{/}` | a room name | bold (`ESC[1m`) |
| `{b}`, `{u}` | bold, underline | `ESC[1m`, `ESC[4m` |
| `{red}` `{green}` `{yellow}` `{blue}` `{magenta}` `{cyan}` `{white}` | colours | `ESC[31m` to `ESC[37m` |
| `{bred}` `{bgreen}` ... `{bwhite}` | bright colours | `ESC[91m` to `ESC[97m` |
| `{/}` | end every style | `ESC[0m` |
| `{{` | a literal `{` | `{` |

Anything else in braces, such as `{0}` or `{foo}`, is left exactly as written. A style that is still open at the end of a line is closed there automatically, so a forgotten `{/}` cannot colour the rest of the screen. Styles can be stacked (`{b}{red}Danger{/}`); `{/}` resets all of them.

**The rule: tag what the player can literally type.** Room exits and the words of the standard messages are done for you. In your own text, tag the exact word or phrase a player would type: `{cmd}browse{/}`, `{cmd}accept cellar{/}`, `{cmd}read{/}` in "You could {cmd}read{/} it". Do not tag ordinary words that merely resemble a command ("a long read"), words typed with a different spelling ("Browse" at the start of a sentence is not what the player types), or placeholders ("ask NPC about TOPIC": tag `ask` and `about`, not `NPC`).

**Never put tags in `Name`, `Ids` or `ShortDesc`.** Those are used for matching and for lists (`Present`, the merged "Two giant rats are here.", shop columns, corpse names, combat messages), and other objects read them as plain strings. Tags belong in text that is only shown: `LongDesc`, details, readables, NPC chat, topics and emotes, refusals, `Write` and `Say` calls. A non-player object (an NPC, a monster) that is told something with `CatchTell` receives the text with the tags as written, neither rendered nor removed.

Two more rules for code:

- Text a player typed must have `{` doubled before it goes into game text, or they could colour their own speech and everyone else's screen. In a class derived from `Thing` call `Esc(text)`: `Write($"You see no '{Esc(args)}' here.\n");`. The standard commands already do this for `say`, `title`, and for every message that repeats an argument.
- `cat` and the editor's `p` show files exactly as stored, so you see your own tags when you edit a room. Everything else is rendered.

```
LongDesc = "A notice hangs by the door. You could {cmd}read{/} it.";
AddChat("Buy, {cmd}sell{/} or just {cmd}browse{/}.");
AddTopic("bed", "Five gold a night. Just {cmd}buy bed{/}.");
```

The first player-facing line of a room, its name, is tagged by `Room` itself; do not tag `ShortDesc`.

## Rooms

### A plain room: details, readables, spawns

`AddDetail` gives scenery for `look at`. `AddReadable` gives text for `read` (the optional third argument is what `look at` shows). `AddSpawn` keeps a creature or item in the room: it is cloned in when the room loads and topped up every `ResetSeconds` (default 300). A killed creature is not replaced while its corpse still lies in the room: the corpse counts as the creature until it is looted to dust, rots (at most ten minutes) or is carried out, and the next reset after that replaces it. The corpse remembers the spawn (room and line) it came from, so a corpse brought in from elsewhere, or a player's corpse, blocks nothing. `AddSpawnOneOf(1, "/domains/example/rat", "/domains/example/bat")` is the same with a roll: each time a creature is cloned in it is one of those named, with equal chances (name one twice to make it twice as likely); one that is alive is never swapped. `Safe = true` forbids fighting.

```csharp
// File: /domains/example/hall.cs
// @inherit /std/room
public class ExampleHall : Room
{
    public override void Create()
    {
        ShortDesc = "Example Hall";
        LongDesc = "A square hall with a worn flagstone floor. A notice hangs by the door.";
        Exits["east"] = "/domains/example/vault_door";
        Exits["south"] = "/domains/example/yard";
        Exits["north"] = "/domains/example/trail";
        Safe = false;
        ResetSeconds = 120;

        AddDetail("floor,flagstones,flagstone", "The flagstones are chipped and swept clean.");
        AddReadable("notice,sign", "The notice reads:\n\"Beware of rats.\"", "A hand-lettered notice. You could {cmd}read{/} it.");

        AddSpawn("/domains/example/rat", 2);
        AddSpawn("/domains/example/potion");
    }
}
```

Treasure in a hidden place is a find, not coins (see "A find" under Items). Room fields and methods: `Safe`, `LogoutRoom` (no longer needed: every player who leaves a room logs in there), `ResetSeconds`, `Exits`, `AddDetail`, `AddReadable`, `AddSpawn`, `AddSpawnOneOf`, `AddEncounter`, `LockExit`, `BlockExit`, `HiddenExit`, `HideExit`, `HideItem`, `HideNode`, `HideClue`, `AddHint`, `DangerBand`, `AddNode`. Override `Reset()` (and call `base.Reset()`) for anything special.

### A room with a locked exit

`LockExit(direction, keyId, refusal)`: only someone carrying an object that answers to `keyId` can use the exit. The key is not used up. The exit is still listed.

```csharp
// File: /domains/example/vault_door.cs
// @inherit /std/room
public class ExampleVaultDoor : Room
{
    public override void Create()
    {
        ShortDesc = "Vault Door";
        LongDesc = "A short passage ends at a heavy iron door.";
        Exits["west"] = "/domains/example/hall";
        Exits["east"] = "/domains/example/vault";
        LockExit("east", "key", "The iron door is locked.");
        AddSpawn("/domains/example/key");
    }
}
```

```csharp
// File: /domains/example/vault.cs
// @inherit /std/room
public class ExampleVault : Room
{
    public override void Create()
    {
        ShortDesc = "Vault";
        LongDesc = "A small stone vault, bare except for dust.";
        Exits["west"] = "/domains/example/vault_door";
    }
}
```

`BlockExit(direction, message)` is the same idea for a way nobody can use yet (a road into the wilderness): the direction is not listed among the obvious exits, and typing it shows the message.

### A room with a door

A door is a closed (or open) barrier on an ordinary exit that players open and close with words. `AddDoor(direction, name, closed, keyId, closesOnReset, description)` goes in `Create()`, **after** `Exits[direction]` is set (a door needs an exit to stand on). Every part but the direction has a default: `AddDoor("east")` is a closed, unlocked door named "door" that is shut again at every reset. **The room on the other side declares the matching door on its own exit back**, in the same way; the two halves are one door and share one state.

```csharp
// File: /domains/example/gatehouse.cs
// @inherit /std/room
public class ExampleGatehouse : Room
{
    public override void Create()
    {
        ShortDesc = "Gatehouse";
        LongDesc = "A cold stone gatehouse. A plank door in the east wall leads out to the courtyard.";
        Exits["east"] = "/domains/example/courtyard";
        AddDoor("east", "plank door", description: "Grey planks bound in black iron, and an iron ring for a handle.");
    }
}
```

```csharp
// File: /domains/example/courtyard.cs
// @inherit /std/room
public class ExampleCourtyard : Room
{
    public override void Create()
    {
        ShortDesc = "Courtyard";
        LongDesc = "A bare courtyard behind the gatehouse.";
        Exits["west"] = "/domains/example/gatehouse";
        AddDoor("west", "plank door", closesOnReset: false);
    }
}
```

What players get, with no more work from you:

- `open DOOR`, `close DOOR`, `unlock DOOR`, `lock DOOR`, where DOOR is the name you gave it ("door", "plank door", "gate"), a direction ("east", "e") or both ("east door"). With one door in the room the name can be left out. `look` shows the door on the exits line ("east (closed plank door)", "(open ...)", "(locked ...)"), and `look at door` describes it with your `description` and says whether it is open.
- A **closed door stops everything that uses the exit**: walking, `flee`, a patrol on its route, and Tracking (which does not read through it; at rank II a creature behind a closed door is the one "Something is close by" line). A locked door is closed too. An open door is an ordinary exit.
- Opening or closing is heard: the room on the other side is told ("The plank door to the west swings open."), and so is the room itself. **Opening a door is loud** for a sneaking Scout (see "Placing a door against sneaking" below).
- The **key**: `keyId` is the id of an item (a "key" such as the Locked exit's); a closed door with a key starts locked, and `unlock` and `lock` need the key in the character's inventory (`unlock` opens nothing: it only turns the lock). A door with no key has no lock.
- **Reset**: unless `closesOnReset: false`, the room's reset shuts the door again (and locks it, if it has a key). Either room's reset does it, for both halves, and the room that shuts it tells both rooms.

How the two halves stay in agreement: neither room keeps the door's state. The register `/secure/doors` does, under the name of the pair of rooms (so **two rooms can share one door only**), and every question a room asks about its door (open? locked?) goes there. Reloading (`update`) either room, or a reset of one, therefore cannot make the two sides disagree. The register accepts a change only from one of the two rooms of that door: no other object (a creature, an item, a wizard's tool in another room) can open, close, lock, unlock or reset anyone's door, and a room in your own home can change only the doors that have it as one end. A door declared on only one side leaves the other room's exit as an open way: declare both. `tests/lint_area.py` reports a door whose partner does not declare it.

`description` is shown by `look at door`. A door shows in a room only through `look` and the exits line: if the door is a feature of the room, give the room a detail for it as well, as for any scenery. Existing locked exits (`LockExit`) are not doors and stay as they are.

#### Placing a door against sneaking

A Scout who is sneaking can slip past creatures that do not notice, in and out of a room, and a door in the way undoes that: **opening a door is loud**. It ends the Scout's sneaking and wakes the room, so every aggressive creature in it engages at once. Use a door when the way beyond should have to be earned by facing what guards it: put it on the exit **behind** the guards (the Overseer Hall's east door has the Elite Guards in front of it), never on an exit that a creature stands behind alone. A door is not needed to stop a Scout in front of a `Boss`: a creature flagged `Boss` always notices a sneaking Scout. See "Sneaking" under Creatures for the `Alert` and `Boss` flags.

#### Sneaking: the `Alert` and `Boss` flags

A Scout who has `sneak` on rolls against every **aggressive** creature (`Aggressive = true`) of a room as they enter, and again as they leave. Two flags in a creature's `Create()` change that creature's roll:

- `Alert = true`: a sentry or guard. +30 points to its chance to notice. Set it on anything that stands watch (the Hollow's guards, the Elite Guards, the corridor's lookouts).
- `Boss = true`: always notices; it never rolls, so it cannot be sneaked past or ambushed. Set it on every boss, whatever else it is.

```csharp
// @inherit /std/monster
public class ExampleSentry : Monster
{
    public override void Create()
    {
        Name = "Gate Sentry";
        Ids.Add("sentry");
        ShortDesc = "a gate sentry";
        LongDesc = "He watches the road and not much else.";
        Level = 3;
        MaxVitality = 30;
        DamageMin = 2;
        DamageMax = 4;
        Aggressive = true;
        Alert = true;
    }
}
```

A creature that is not `Aggressive` is never rolled for. The chance is 50% - 5% for each point of the Scout's Grace above 5 + 5% for each level the creature is above the Scout, kept between 10% and 90%, + 30% if `Alert`, less the Scout's Sneak rank (0 / 10 / 20 points), and never below 5%. Where an unnoticed Scout should not slip past, put a door (above); where he should not be able to ambush, set `Boss`. Creatures written under a wizard's home directory have no standing to be rolled for and always notice, as every creature did before sneaking.

### A room with random encounters

`AddEncounter(path, percent)`: each time a player walks in there is that chance that the creature wanders in, if none from this room is still alive and a minute has passed since the last. The same rule holds for corpses: no new encounter while the corpse of this room's previous one still lies here. An encounter that is not fighting wanders off at the next reset.

```csharp
// File: /domains/example/trail.cs
// @inherit /std/room
public class ExampleTrail : Room
{
    public override void Create()
    {
        ShortDesc = "Example Trail";
        LongDesc = "A muddy trail winds between dripping trees.";
        Exits["south"] = "/domains/example/hall";
        ResetSeconds = 60;
        AddEncounter("/domains/example/rat", 50);
    }
}
```

### A room with a hidden exit

`HideExit(direction, destination, hintDetail, difficulty, foundLine = "", landmark = false)` declares an exit that is **not listed** and cannot be walked (typing it answers "What?", as if it did not exist) until the character has found it. There are two ways to find it, and you choose them:

- **`search`** in the room: each attempt is a d20 roll plus the character's bonus (one point of Insight above 5, a Scout's Keen Eye +2, +3 for naming the spot) against `difficulty`: `SearchEasy` (7), `SearchModerate` (12), `SearchHard` (17), `SearchVeryHard` (22), or a number from 6 to 25. A natural 20 always finds it and a natural 1 never does, so the chance is between 5% and 95%; one point of bonus is 5%. A failed search starts a 60-second wait for that character in that room. Searching is an action on the combat clock and takes 3 seconds; it cannot be used while fighting, ends sneaking and resting, and an attack breaks it off. A room with nothing to find gives the same plain line as a room where the attempt failed. See "A hidden thing" below for the other kinds of hidden thing and the full rules.
- **Looking at a detail**: `hintDetail` is a comma-separated list of the names of a detail you added with `AddDetail`; `look at` any of them finds the exit for certain. Use `""` if only searching should find it (a hidden exit that should need the search leaves the hint empty), and `difficulty` 0 if only looking should.

The older `HiddenExit(direction, destination, hintDetail, findChance, foundLine = "")` still works: its percent becomes a difficulty (21 less a twentieth of the percent: 10% is 19, 20% is 17; 0 is found only by the detail), which is the same chance for an Insight 5 character who is not a Scout. New exits use `HideExit`. A secret door is `HideExit` and then `AddDoor` on the same direction (and the far room's `AddDoor` as usual): finding the exit shows the way, and the door still has to be opened.

When a character finds the exit they read `foundLine` (a standard line if you give none) and from then on it is listed among their exits and usable; the record is saved with the character at once, so it survives logout and restart. Other characters see nothing: until they find it themselves the exit is not listed for them, and when someone leaves by it they read "Name leaves somewhere." (a character who has found it reads the direction). Wizards (level 1 and up) see every hidden exit in the list marked `(hidden)`, and `stat here` lists them with their difficulty and detail; a wizard still has to find an exit before walking it. The room on the far side needs nothing special: give it an ordinary return exit. A hidden exit can be locked like any other (`LockExit`), and `flee` never uses one. `landmark: true` makes the first time a character finds it a Chronicle event (`discover.hidden_find`, Renown 2 and 10 for the first on the server); use it only for a secret way to a new place.

To be told when a character first finds an exit, override `ExitFound(ObjectRef who, string direction)` in the room. It runs once for each character and exit, at the moment of discovery, and does nothing by default (the Chronicle's discovery events will use it). It is `protected`: only the room runs it.

```csharp
// File: /domains/example/secret_study.cs
// @inherit /std/room
public class ExampleSecretStudy : Room
{
    public override void Create()
    {
        ShortDesc = "Example Study";
        LongDesc = "A quiet study lined with dusty shelves, one tall bookcase standing slightly out of true.";
        Exits["east"] = "/domains/example/hall";
        AddDetail("bookcase,shelves,shelf", "The bookcase is not quite flush with the wall, and the dust on the floor in front of it is scuffed in an arc.");
        HiddenExit("west", "/domains/example/hidden_cellar", "bookcase,shelves,shelf", 25,
            "You lean on the bookcase and it swings aside on a hidden hinge. A way leads {cmd}west{/}.");
    }

    protected override void ExitFound(ObjectRef who, string direction)
    {
        // Optional: report the discovery (a quest step, the Chronicle). Runs once per character.
    }
}
```

```csharp
// File: /domains/example/hidden_cellar.cs
// @inherit /std/room
public class ExampleHiddenCellar : Room
{
    public override void Create()
    {
        ShortDesc = "Example Hidden Cellar";
        LongDesc = "A cramped cellar behind the bookcase, smelling of old paper.";
        Exits["east"] = "/domains/example/secret_study";
    }
}
```

### A hidden thing

Searching finds more than exits. Every kind is declared in the room's `Create()` in one or two lines, with a difficulty from `SearchEasy` (7), `SearchModerate` (12), `SearchHard` (17) and `SearchVeryHard` (22) (or a number from 6 to 25), the words `search NAME` takes (each also an `AddDetail` key of the room, so `look at NAME` works), the line the finder reads, and, for things found by touch or smell, `byFeel: true`:

```csharp
HideItem("honey", "/domains/hollow/obj/craft/honey", SearchEasy, "sacks,sack", "Under the sacks you find a jar of honey.");  // once per reset
HideNode("herbs", "/domains/hollow/obj/cave_herbs", SearchModerate, "crack,draught", "In the crack you find pale herbs.", byFeel: true);
HideClue("tally", SearchModerate, "hooks,hook", "Behind the last hook is a slip of paper.", "slip,paper", "The text of the clue.");
```

- **`HideItem`** is for a small, cheap thing that may come back: the first character to find it takes a copy of the item, and until the room's own timed reset nobody else finds anything there ("Someone has been before you"). Nothing is recorded on the character. Use it for a material or a consumable worth a few gold at most.
- **A hidden find** is for treasure and anything that must not be farmed: an ordinary find file (see "A find") with `SearchDifficulty`, `SearchNames`, `FoundLine` and, if it is found by feel, `ByFeel = true` set in `Create()`. Until a character finds it, it is not in the room's list, and `look at` and `get` say they see no such thing; afterwards it is an ordinary find (taken once, for less each time). A character the register lists as having taken it counts as having found it.
- **`HideNode`** puts a node nobody can see, `harvest`, or gather from until they have found it; the charges and regrowth are shared. **`HideClue`** hides a scrap of writing; after finding it `read` with one of `readNames` shows the text to that character and to nobody else.
- **Hints.** Every room that hides something says so in a detail, and the detail's words are what `search NAME` takes. The room's `LongDesc` mentions the first of those words, so a player can read their way to it. The first things a new player meets say "You could {cmd}search{/} it" outright; a Hard thing says that more than one try may be needed. Looking never finds an item, node or clue; only an exit's hint detail finds it by looking.
- **A hint that goes away.** `AddHint(thing, sentence, detailNames, detailAfter)` ends a hint once the thing it points at has been found, taken or is gone for that character: `sentence` is a sentence of the `LongDesc` (written there as usual, so the lint reads it) that the room leaves out for them, and the details in `detailNames` read `detailAfter` instead of their first text. `thing` is a hidden exit's direction, the id of a `HideClue`, `HideNode` or `HideItem` (an item's hint ends while it is taken, until the reset), or the file of a hidden find (its hint ends when the character has found it or taken from it). A wizard always sees the hint. A room that has no `AddHint` keeps its hints for ever, as before.
- **Words.** `search` alone searches the room; `search THING` rolls only the hidden things whose names include THING, with +3. If THING names a find that the character can already see in the room, the find takes the word instead (`search bundle` takes a found bundle, as `get bundle` does).
- **The dark.** A room may override `protected virtual int SearchModifier(ObjectRef searcher, bool byFeel)` to make searching there harder (a negative number) or easier; it does nothing by default. docs/specs/light.md uses it.
- **Chronicle.** Only a secret way to a new place may be a Chronicle first (`landmark: true` on `HideExit`); items, clues and nodes never are. Override `ThingFound(ObjectRef who, string id)` to do something when a character finds a thing (it runs once per character and thing).
- **Lint.** `tests/lint_area.py` Check 15 reports a duplicate id, a difficulty that is not a constant or 6 to 25, a clue with no `readNames`, a far room with no way back, and names that are no `AddDetail` key of the room (errors); and a first name missing from the `LongDesc`, a hidden find over 20 gold, a once-per-reset item worth over 5 gold, and a shop in the room (warnings).
- **Where it works.** The rules of finds apply: a hidden find, node or item must be a file in a trusted tree and in a room of a trusted tree; one under `/wiz` hides and finds as a test would, is capped as found exits are, and pays nothing from the register.

The numbers and the full design are in docs/specs/search.md.

### A room with a level band

`DangerBand(low, high)` says the room is ground for characters of level `low` to `high`. A character who walks (or flees) from a room that is not dangerous to them into one whose `low` is two or more above their level reads one line, "this ground is more dangerous than you are ready for", once for that entry; walking on within dangerous ground does not repeat it. Nothing else changes: `look`, `consider` and `score` show no number, and wizards read the band in `stat here`. To give a whole directory a band, put it in the `area.cs` beside the rooms (`BandLow = 6; BandHigh = 8;`, next to `AreaName`); a room that calls `DangerBand` keeps its own.

```csharp
// File: /domains/example/watch_post.cs
// @inherit /std/room
public class ExampleWatchPost : Room
{
    public override void Create()
    {
        ShortDesc = "Example Watch Post";
        LongDesc = "A ruined watch post, its roof gone, at the edge of the wild country.";
        Exits["south"] = "/domains/example/trail";
        DangerBand(6, 8);
    }
}
```

```
// Path: /domains/example/area.cs   (every room in the directory takes this band unless it sets its own)
// @inherit /std/area
public class ExampleArea : Area
{
    public override void Create() { AreaName = "The Example"; RegionName = "Greenvale"; BandLow = 6; BandHigh = 8; }
}
```

### A room with a resource node

`AddNode(path)` (or `AddNode(path, count)`) places a resource node in the room, as `AddSpawn` places a creature: it is cloned in when the room loads and put back at reset if it is gone. A node does not need anything else from the room; it regrows by itself. See "Resource nodes" below for the node file.

```csharp
// File: /domains/example/berry_patch.cs
// @inherit /std/room
public class ExampleBerryPatch : Room
{
    public override void Create()
    {
        ShortDesc = "Example Berry Patch";
        LongDesc = "A sunny bank above the trail where brambles have taken over.";
        Exits["south"] = "/domains/example/trail";
        AddNode("/domains/example/berry_bush");
    }
}
```

## People

### A peaceful NPC: chat, topics, emotes

An `Npc` cannot be attacked. `AddChat` lines are given in turn by `talk <npc>` (and wrap round); the first is its main line. `AddTopic(keywords, line)` answers `ask <npc> about <keyword>` for any of the comma-separated keywords. `AddEmote(line, percent)` is an idle action shown while a player is present (percent chance per two-second heartbeat). Give it `Ids` so players can type short names. `AddChatAfterQuest(questId, line)` replaces the main line for a player who has completed that quest (Harland thanks the player this way).

```csharp
// File: /domains/example/villager.cs
// @inherit /std/npc
public class ExampleVillager : Npc
{
    public override void Create()
    {
        Name = "Maren";
        Ids.Add("villager");
        Ids.Add("woman");
        ShortDesc = "Maren the weaver";
        LongDesc = "A cheerful woman with ink-stained fingers and a shuttle in her belt.";
        Level = 1;
        MaxVitality = 12;
        AddChat("Good day to you.");
        AddChat("The wool this year is the best I have seen.");
        AddTopic("wool,weaving", "Sheep, mostly. Then a great deal of patience.");
        AddTopic("rats", "They get into everything.");
        AddEmote("Maren hums as her shuttle flies back and forth.", 10);
    }
}
```

### Wandering creatures, ranges and generators

A creature can **wander** inside a **range**, and a **generator** can keep a **population** of creatures alive in one. All of it is run by one daemon, `/secure/population`, and costs nothing while no player is in the range (the design is the game's `docs/specs/wandering-and-generators.md`).

**Ranges** are named in the directory's `area.cs`:

```csharp
DefineRange("meadow", "/domains/example/wood/meadow*");                                    // a path ending in * is every room whose path starts so
DefineRange("wood", "/domains/example/wood/*", except: new[] { "/domains/example/wood/shrine" }, crowd: 5);
Generators.Add("/domains/example/wood/gen/wolves");
```

Several paths may be given, separated by commas. A range is known everywhere as its area's directory and its name (`/domains/example/wood:meadow`); in its own area the name alone is enough. `crowd` is the most wanderers one room may hold (default 3). Always outside every range: for a monster, a `Safe` room; for any creature, a wizard's home (unless the creature belongs to it) and `/std/void`. A room may say `NoWander = true;` (nothing wanders in) or `NoWanderExit("north");` (nothing wanders out that way); neither touches patrols, players or things that flee.

**A wanderer**: in the creature's `Create()`, `SetWander(40, 90);` (a step every 40 to 90 seconds; at least 10; a third argument is the chance of stepping at each turn), and optionally `WanderRange = "meadow";` (default: the rooms of the directory it appeared in) and `MaxSteps = 4;` (a leash). `WanderArrive` and `WanderLeave` are its lines ("{name} wanders in from {from}." / "{name} wanders off {dir}."); in the dark they read "Something comes in." and "Something moves off." At its turn it stays if it is fighting or still has an enemy, hurt, held, or was spoken to in the last `WanderTalkPause` (20) seconds; otherwise it takes one ordinary exit it can use (never a hidden one, a locked one or a closed door), in its range and leash, not into a room holding the crowd, and, if it is aggressive, not into a room where a player is already fighting, never straight back unless that is the only way. An aggressive wanderer that walks in on a player attacks as if the player had walked in. A room's own spawn may wander too; it still counts as that room's.

**A generator** is one small file, listed by its area:

```csharp
// File: /domains/example/wood/gen/wolves.cs
// @inherit /std/generator
public class ExampleWolves : Generator
{
    public override void Create()
    {
        Range = "wood";                 // required
        Population = 6;                 // 1 to 50
        RespawnSeconds = 420;           // 30 or more; a death's replacement is due this long after it, give or take a quarter
        Make("/domains/example/mob/wolf", weight: 5);
        Make("/domains/example/mob/ancient_wolf", weight: 1, max: 1);
        SpawnIn("/domains/example/wood/thicket", "/domains/example/wood/ravine");   // default: the single rooms the range names
        Wander(60, 120);                // the pace of what it makes; Wander(0, 0) keeps them still
    }
}
```

Also `MaxSteps` (a leash), `FullAtStart = false` (begin empty and fill at the respawn rate), `ArriveInSight` (if every `SpawnIn` room has a player, one may appear in front of them with this line), and three hooks to override: `Made(creature, room)`, `Died(creature, killer)`, `Cleared(killer)`. The rules: the number counted is the living, plus their corpses still lying anywhere, plus replacements due; a new creature appears only in a `SpawnIn` room with no player in it (never the room a player has just walked into) and fewer than the crowd; a kind's file that does not load is logged once and left out until the file or the generator is updated. Creatures of a generator that replaces faster than 300 seconds never carry a hidden class's summons; the register sets that itself.

**Asleep and awake.** A range is awake while a player is in one of its rooms and for 60 seconds after; asleep nothing of it runs. Waking the first time fills it; after more than two minutes asleep, what fell due is made and the wanderers are scattered over loaded rooms with no player, so the world looks as if time had passed. One beat every 5 seconds while anything is awake: at most 40 steps, 5 creatures made (one for each generator) and 1 room loaded in a beat, over the whole game. Nothing is saved: after a restart every population starts full.

**Looking.** Every wizard: `population [text]` (each range, its generators with alive, of, due and killed, and the rooms' own spawns), `stat` on a creature (its range, leash and next turn). Level 10: `population wake|sleep|fill|clear GENERATOR`, written to the driver log. Code may ask the register `QueryAlive(generator)`, `QueryCount(range, kind)`, `QueryWhere(generator)` and `QueryState(generator)`; nothing is sent to clients. In a wizard's home all of it works for that home only: at most 5 generators and 50 creatures. Lint (check 21) checks every generator and prints its supply: the most creatures, experience and gold it can give in an hour. For aggressive wanderers keep the time between arrivals in a room (rooms of the range x average pace / wanderers) at 180 seconds or more.

### A patrol

`/std/patrol` is an `Npc` that walks. `SetRoute(rooms, paceSeconds, loop)` gives it an ordered list of room paths and the seconds between steps; with `loop` false it walks the route there and back, with `loop` true the last room must lead on to the first. Put it in the first room of its route with `AddSpawn`. The people in the rooms read an arrival line and a departure line (`ArriveLine` with `{name}` and `{from}`, `LeaveLine` with `{name}` and `{dir}`; the defaults read "A ranger arrives from the south." and "A ranger leaves north."). The rules:

- Its walking (the lines, the move) is the same code as a wanderer's step (`/std/npc`'s `WalkThrough`).
- It walks only through **real exits**: an ordinary exit in the room it is in that leads to the next room of the route. A missing exit, a locked exit it has no key for, a closed door, and a hidden exit all stop it (it stays where it is and tries again at the next step; `stat` counts the blocked steps).
- It does not walk while it is **fighting**, and it stands still for `TalkPauseSeconds` (default 20) after a player uses `talk` or `ask` on it.
- `DefendPlayers = true`: if a creature is fighting a player in the room the patrol is in (or the patrol arrives where one is), the patrol joins against the creature. A patrol is peaceful (it cannot be attacked) unless you set `Peaceful = false`; give it `Level`, `MaxVitality`, damage and, if you like, combat actions as for any creature.
- If it **dies** it leaves the world and comes back after `ReturnSeconds` (default 300) in the first room of its route, at full health. It leaves no corpse.
- **Cost.** A patrol with no player in any room of its route has no walking call-out and no heartbeat. All it does is look every `PollSeconds` (default 15) whether any player stands in one of its route's rooms, which is a comparison of room names for each player on the game, and it loads no room. The moment a player is on the route it walks, and when the last one leaves it stops again where it is. Patrols are therefore free in the quiet parts of a long road.
- A patrol defined under `/wiz` walks only in its own wizard's home, and no other patrol enters `/wiz`.

```csharp
// File: /domains/example/ranger.cs
// @inherit /std/patrol
public class ExampleRanger : Patrol
{
    public override void Create()
    {
        Name = "Ranger Hale";
        Ids.Add("ranger");
        Ids.Add("hale");
        ShortDesc = "Ranger Hale of the Riverwatch";
        LongDesc = "A weathered ranger in a green cloak, a longbow across her back, who walks the road as if she owned every stone of it.";
        Level = 5;
        MaxVitality = 120;
        DamageMin = 4;
        DamageMax = 7;
        DefendPlayers = true;
        ReturnSeconds = 600;
        SetRoute(new[] { "/domains/example/hall", "/domains/example/trail" }, 30);
        ArriveLine = "{name} strides in from {from}, eyes on the treeline.";
        AddChat("Keep to the road after dusk.");
        AddTopic("road", "Quiet, today. That is when I worry.");
    }
}
```

To place it, give the first room `AddSpawn("/domains/example/ranger");`.

### A shopkeeper

`AddStock(path, price)` is always on sale; `AddRareStock(path, price, percent)` is rolled when the shopkeeper is created and again at each reset of its room. Players use `browse` (a numbered list: type the number twice to buy that thing, as `buy NAME` does; see "Offering a choice"), `buy`, `sell` (pays half the item's `Value`; refuses items worth nothing and quest items) and `value`. Shopkeepers are `Npc`s, so they can also chat. Put one in a room with `AddSpawn`.

```csharp
// File: /domains/example/shopkeeper.cs
// @inherit /std/shopkeeper
public class ExampleShopkeeper : Shopkeeper
{
    public override void Create()
    {
        Name = "Orrin";
        Ids.Add("shopkeeper");
        Ids.Add("trader");
        ShortDesc = "Orrin the trader";
        LongDesc = "A round man behind a counter, who weighs everything twice.";
        Level = 2;
        MaxVitality = 25;
        AddChat("Everything is priced fairly. Mostly.");
        AddChat("Try {cmd}browse{/} to see what I have.");
        AddStock("/domains/example/sword", 10);
        AddStock("/domains/example/potion", 15);
        AddRareStock("/domains/example/helm", 40, 30);
    }
}
```

#### A merchant's trade and second-hand shelf

A shopkeeper that says nothing more buys anything of value, and what it buys is gone. Give it a trade and two things change: it buys only what belongs to the trade, and what players sell it goes on a **second-hand shelf** for the next customer.

```csharp
DealsIn("weapon", "armor", "ore");                 // the kinds of goods; "*" is everything; none at all: buys nothing
AlsoDealsIn("/domains/example/pelt");              // single files, whatever their kind
NeverDealsIn("/domains/example/helm", "blood");    // files or kinds left out of the above
NotMyTrade = "Orrin shakes his head. \"Steel, friend. Only steel.\"";   // said instead of the plain refusal
PaysFactor = 0.5; ResaleFactor = 1.0;              // the defaults: pays half the value, asks the whole of it
```

**What kind a thing is** (`QueryGoodsKinds()`) follows from its type: a weapon is `weapon` and its category (`bow`, `sword`); something worn is `armor` (a shield also `shield`), or `trinket`; `/std/skin`, `/std/blood` and `/std/meat` are `skin`, `blood` and `meat`; a consumable is `food` (eaten), `drink` or `medicine` (applied); a material is `material` and each of its categories in the materials table (`herb`, `cloth`, `ore`); then `tool`, `light` and `book`. Anything else is `misc`. A file that wants another answer sets it, and that replaces the type's: `GoodsKinds.Add("potion");`.

**Two flags on an item.** `NoMerchant = true` : no merchant buys it, with a trade or without; it passes only from player to player (blood the beast table marks scarce is always so). `NoResale = true` : merchants buy it and it is gone, never on a shelf; for a boss's drop, a find or a quest's reward, which each character is meant to earn. Quest items and bound items are never bought.

**The shelf** (`/secure/resale`) holds save records, one shelf for each merchant's file, at most 20 entries: things alike (file, quality, properties) share an entry of up to 50; when it is full the oldest entry goes. What the merchant sells every day goes back to its stock. What a wizard sells is not kept. `browse` marks these lines `second-hand`; `buy` and `value` take a name, which the ordinary stock answers first, or `second-hand NAME`. The shelf is saved at every sale and purchase and is there after a restart; a thing that spoils, or whose file no longer loads, is dropped.

A merchant that binds its own `sell` in place of the shopkeeper's has no part in this.

## Creatures

### A monster with loot

Set the numbers in `Create()`. `Aggressive` attacks anyone who walks in; `Assist` (default true) joins fights against other monsters. On death the players who hurt it share `XpValue` experience at once (by damage, with a 10% bonus for the killing blow; a lone killer gets all of it), and a **corpse** appears holding `GoldMin`-`GoldMax` gold and each `AddLoot(path, percent)` item that was rolled in. Those players (and nobody else for half an hour) loot it with `loot`. Use `DeathMessage` to replace the standard "dies." line. Level is for the to-hit roll; `ToHit` and `Armor` are bonuses (see GAME_SYSTEMS.md for the formulas and the Hollow's creature table).

```csharp
// File: /domains/example/rat.cs
// @inherit /std/monster
public class ExampleRat : Monster
{
    public override void Create()
    {
        Name = "Example Rat";
        Ids.Add("rat");
        ShortDesc = "an example rat";
        LongDesc = "A rat that exists to be tested.";
        Level = 1;
        MaxVitality = 5;
        DamageMin = 1;
        DamageMax = 2;
        ToHit = 0;
        Armor = 0;
        XpValue = 8;
        GoldMin = 1;
        GoldMax = 3;
        Aggressive = true;
        BaseReaction = 2.0;
        AddCombatAction("bite", "Bite", preparation: 0, recovery: 0.5);
        AddLoot("/domains/example/potion", 100);
    }
}
```

### Tags: what a creature is and how it hits

Every creature declares `Tags.Add("goblin"); Tags.Add("melee"); Tags.Add("blunt"); Tags.Add("mace");` after its short description: a nature (`beast`, `goblin`, `orc`, `elf`, `human`, `undead`, `spirit`, `plant`, `construct`), the reach and damage type of its basic attack, and a kind (a weapon kind, or a natural one: `bite`, `claw`, `gore`, `kick`, `slam`, `lash`, `touch`, `spit`, `thorns`, `sling`). `sling` is a stone thrown from a sling: ranged and blunt, with its own hit words (graze, pelt, pelt hard, batter brutally); a creature that slings declares `Tags.Add("ranged"); Tags.Add("blunt"); Tags.Add("sling");` and a ranged action with `tagKind: "sling"`, and a description that names a sling needs such an attack (check 18). The flags `Boss`, `Elite`, `Alert`, `DarkSight` and `Feel` become the tags `boss`, `elite`, `alert`, `darksight` and `feel` by themselves; read them with `HasTag`. An action that differs says so: `AddCombatAction("bash", "Shield Bash", ..., reach: "melee", damage: "blunt", tagKind: "slam")`. Words of a blow come from the kind and the damage type, so a creature that the text arms with a spear needs a piercing action. `tests/lint_area.py` checks the tags (check 17) and the name words (check 18).

### Timing: a creature with one action, and one with a pattern

Combat has no rounds: every creature acts on the event clock of [COMBAT_TIMING.md](COMBAT_TIMING.md), exactly as a player does. A creature has a **base Reaction Time** (`BaseReaction`, 1.0 fast to 6.0 slow, steps of 0.5; default 2.5, the same as a player) and a list of **actions**. Each action has a `preparation` (a wind-up before it takes effect, 0 for a plain attack) and a `recovery`, both in time units of 2 seconds, and the time to its next action is `(Reaction Time + recovery) x 2` seconds. A rat with Reaction Time 2.0 and a bite with recovery 0.5 acts every `(2.0 + 0.5) x 2 = 5` seconds. The rest of the numbers (Vitality, damage, to hit, armor) work as before; because actions are several seconds apart, damage and Vitality are larger than they were when a round was 2 seconds (the table in GAME_SYSTEMS.md has the Hollow's).

- **A creature with one action** needs one line of data and no code: `AddCombatAction("bite", "Bite", preparation: 0, recovery: 0.5);`. A creature that declares no action at all uses the plain attack of its weapon, or its fists (recovery 0.5).
- **A creature with several actions** declares them all and overrides `ChooseAction`, which is called whenever the creature is ready and has an enemy. `ActionsTaken()` counts the actions chosen so far in this fight (0 while choosing the first), so a fixed rhythm that players can learn is a one-liner. `windUp` is the verb phrase the room reads when the preparation begins ("The ogre rears back..."): always give a prepared action one, because it is how a player sees the blow coming. `damageMultiplier` scales an attack. Other kinds of action (a summons, a shout) use `kind:` with your own word and are done in an override of `Special(CombatAction action, ObjectRef? target)`; see `/domains/hollow/mob/goblin_overseer`.
- The fight rules for everybody: the one who starts a fight acts at once; everyone drawn in (the one attacked, monsters that assist) waits their own Reaction Time x 2 seconds before the first action; an aggressive creature starts the fight as soon as a player's arrival is complete (the room is described first, then "attacks you!"; the player cannot just walk on, only `flee`), and then waits that long before its first action; an action aimed at someone who has died or left is wasted.
- **A creature that cannot be attacked for a time** (a chief behind his guards, an archer across a chasm) overrides `FightRefusal` and returns the sentence the attacker reads, or null when it may be attacked: `public override string? FightRefusal(ObjectRef attacker) => !QueryInCombat() && Guarded() ? "His guards stand between you and him." : null;`. `kill` and every skill or spell aimed at it are refused in those words and cost nothing. It is asked only when a fight would start, so it does not end one that is on; the `QueryInCombat()` above lets others join a fight that has begun. Set `Assist = false` as well, or the chief joins the fight as soon as a guard is attacked. Use `Peaceful` for someone who can never be attacked.
- **Creatures recover after a fight.** A creature (never a player) that has been out of a fight for `RecoverySeconds` (20) with none of its enemies in its room returns to full Vitality, Endurance and Focus and loses the harmful timed effects, bars and restraints placed on it; if anyone can see it, the room reads "The wolf's wounds have closed." An enemy still in the room, even one whose connection has dropped, keeps the fight alive. A creature that calls helpers registers each with `AddHelper(helper)` after moving it into the room: when it recovers, its helpers leave ("The pup slinks away.") and `Recovered()` is called, which a creature overrides to clear whatever stops it calling for help twice in one fight. If the summoner is killed, its helpers are left as they are. Set `NoRecovery = true` in `Create()` for a creature that must keep its wounds between fights.

```csharp
// File: /domains/example/drake.cs
// @inherit /std/monster
public class ExampleDrake : Monster
{
    public override void Create()
    {
        Name = "Example Drake";
        Ids.Add("drake");
        ShortDesc = "an example drake";
        LongDesc = "A small drake that exists to be timed.";
        Level = 3;
        MaxVitality = 40;
        DamageMin = 3;
        DamageMax = 5;
        XpValue = 30;
        Aggressive = true;
        BaseReaction = 4.0;
        AddCombatAction("claw", "Claw Swipe", preparation: 0, recovery: 1.0);
        AddCombatAction("breath", "Fire Breath", preparation: 1.0, recovery: 3.0, windUp: "rears back and swells its chest", damageMultiplier: 2);
    }

    /// <summary>Claw Swipe, Claw Swipe, Fire Breath, and round again.</summary>
    protected override CombatAction ChooseAction(ObjectRef target) => FindAction(ActionsTaken() % 3 == 2 ? "breath" : "claw")!;
}
```

The drake claws every `(4.0 + 1.0) x 2 = 10` seconds, and every third action the room reads "An example drake rears back and swells its chest..." two seconds before the breath lands, which then costs it `(4.0 + 3.0) x 2 = 14` seconds in all. `stat drake` lists both actions with their delays.

### Resource nodes

`/std/node` is a thing in a room that cannot be picked up and holds **charges**. It knows its `Kind` (free text: "berry bush", "herb patch"), its `Difficulty` (an integer you choose; the crafting system decides what it means), its `Charges` (the most it holds), and its `RegrowSeconds`: each charge that is taken comes back that long afterwards, for everyone (a node picked clean by one character is bare for the next until it regrows). `FullDesc` is what `look` shows while it has charges, `PickedDesc` while it has none, and `PickedShort` replaces its line in the room's list while it is bare. The node answers to its `Name`, its `Ids` and the words of its `Kind`.

Other code gathers with `TryGather(ObjectRef who)`, which takes one charge and returns true, or returns false if the node is bare or `who` is not alive and in the room with it, and reads `QueryKind()`, `QueryCharges()`, `QueryMaxCharges()`, `QueryDifficulty()` and `QueryRegrowSeconds()`. The node does not build the `harvest` command, tools, skills or what a charge yields; the crafting engine does that on top.

```csharp
// File: /domains/example/berry_bush.cs
// @inherit /std/node
public class ExampleBerryBush : Node
{
    public override void Create()
    {
        Name = "Berry Bush";
        Ids.Add("bush");
        ShortDesc = "a berry bush";
        PickedShort = "a picked-over berry bush";
        Kind = "berry bush";
        Charges = 3;
        RegrowSeconds = 600;
        Difficulty = 2;
        FullDesc = "A thorny bush heavy with dark red berries.";
        PickedDesc = "A thorny bush, picked clean. A few shrivelled berries cling to the lowest twigs.";
    }
}
```

## Items

Every item has `Name`, `Ids` (words that name it), `ShortDesc` (with article, for lists), `LongDesc` (for `look at`) and optionally `Value` (gold for one Common item; shopkeepers pay half; 0 means they will not buy it), `QuestItem = true` (cannot be sold or given away) and `ReadText` (shown by `read`). Quality and stacks are below, under "Quality and stacks".

### A weapon

`wield` it. Damage replaces the unarmed 2-5; `ToHit` is added to attack rolls. Two timing fields: `ReactionMod` is added to the wielder's Reaction Time for as long as it is wielded (heavy weapons are slow to bring to bear), and `Recovery` is the Recovery of a basic attack with it. A player with Reaction Time 2.5 attacks every `(2.5 + ReactionMod + Recovery) x 2` seconds: 6 with fists, 9 with this sword (`0.5` and `1.0`). A slower weapon must hit harder so that its damage per second is no worse (see the weapon table in GAME_SYSTEMS.md). Set `Category` to one of `dagger`, `sword`, `spear`, `axe`, `mace`, `staff`, `bow`: a character may only wield categories their calling allows (`Magic = "the blade is enchanted: +2 to hit"` is a note shown by Appraise and Magical Lore).

**Tags.** A weapon declares what it is with `Tags.Add(...)`, one per family: a reach (`melee`, `ranged`, `thrown`), a damage type (`slashing`, `piercing`, `blunt`), a kind (the category word: `sword`, `axe`, `mace` and so on) and a material (`iron`, `wood` and so on). If you add no kind tag the `Category` is the kind. A kind implies a reach and a damage type, so a plain sword is melee and slashing without saying so; add the others only to differ (a thrown spear). The words of a blow follow the damage type, and `appraise`, `examine` and the shops show "a sword (slashing, melee)". A misspelt or unknown tag is dropped by the registry without an error (`stat` shows what was dropped; the lint makes it an error). A description and an attack must agree: a creature whose text carries a hammer has a hammer blow (`mace`, `blunt`), not a spear jab (the lint warns when a description names a weapon that none of its attacks use).

```csharp
// File: /domains/example/sword.cs
// @inherit /std/weapon
public class ExampleSword : Weapon
{
    public override void Create()
    {
        Name = "Example Sword";
        Ids.Add("sword");
        ShortDesc = "an example sword";
        LongDesc = "A plain blade, balanced for testing.";
        DamageMin = 9;
        DamageMax = 14;
        ToHit = 0;
        ReactionMod = 0.5;
        Recovery = 1.0;
        Value = 10;
    }
}
```

**A coating.** What is spread on a blade and acts when a blow lands (an oil, a poison, a blessing) is a property of the weapon: `weapon.Call<bool>("SetProperty", "coating", "/domains/example/oils")` names the program that knows what it does, in a trusted tree; it may keep more properties of its own beside it (how many blows are left), and clears `coating` when the coat is used up. For every blow of the wielder's own attack that lands (not a glancing one) the program is told `CoatedBlow(weapon, wielder, target, damage)`, after the damage: the target may be dead. `CoatLine(weapon)` is the line shown to whoever looks at the weapon. The properties are saved with the item. `tests/coating_test.py`.

### Armor

`wear` it. `Slot` is one of `shield`, `body`, `head`, `trinket`. `ArmorValue` adds to the wearer's armor; `MaxVitalityBonus` (optional) adds to maximum Vitality while worn. `ReactionMod` (optional, default 0) is added to the wearer's Reaction Time while worn: a shield or heavy armor makes its wearer a little slower. `Category` is `light`, `medium` or `heavy` for body and head armor (it decides who may wear it; a shield or trinket needs none). `WornBy` and `NotWornBy` restrict a piece by calling as well (next section).

Armour tags: the `Category` is the armour tag (`light`, `medium`, `heavy`; shown in words as "light cloth armour" with the material) and `Tags.Add("cloth")` or `"leather"`, `"iron"` and so on gives the material.

```csharp
// File: /domains/example/helm.cs
// @inherit /std/armor
public class ExampleHelm : Armor
{
    public override void Create()
    {
        Name = "Example Helm";
        Ids.Add("helm");
        Ids.Add("helmet");
        ShortDesc = "an example helm";
        LongDesc = "A dented iron cap.";
        Slot = "head";
        ArmorValue = 1;
        MaxVitalityBonus = 0;
        ReactionMod = 0.0;
        Value = 15;
    }
}
```

### Restricting a piece by calling

Armour and weapons are restricted by weight or kind (`Category`) alone unless the file also names callings. Both fields are lists of calling ids (`"warrior"`, `"scout"`, `"priest"`, `"mage"`, `"adventurer"`), set in `Create()`, and both work on armour **and** on weapons:

```csharp
WornBy.Add("mage");       // only these callings may wear (or wield) it ...
WornBy.Add("priest");
NotWornBy.Add("mage");    // ... and these may not (use one or the other; if both are set, both rules apply)
```

With neither, the category decides, as always. An advanced class, subclass or prestige class counts as the calling it grew from: a Mage who has become a Mage-advanced class is still a Mage here. What the game does with the rule:

- `wear` and `wield` refuse in words that say who the piece is for ("You cannot wear a leather jerkin. Mages cannot wear it." / "Only Mages and Priests can wear it."). The calling rule is checked first, then the weight category.
- `look at` and `appraise` add the same sentence, so the description needs no words of its own about it (the Leather Jerkin and the Scholar's Robe keep theirs for flavour).
- A shop's `browse` appends the restriction to the line: `A scholar's robe    40 gold  (Mages and Priests only)`, `A leather jerkin   50 gold  (not for Mages)`.
- `buy` warns before it takes any gold when the buyer's calling bars the piece, and sells it only if the buyer says the same `buy` again within two minutes ("No gold has been taken. Say buy ... again if you want it anyway.").
- A piece worn when a rule arrives (a character saved before the rule) stays worn at login until it is taken off; it cannot be put back on.
- Nothing outside the character puts a piece on it: `Equip` is not a public method, so another object (a wizard's, say) cannot dress a player in a forbidden piece.

Applied in the Hollow: the Leather Jerkin (`NotWornBy.Add("mage")`) and the Scholar's Robe (`WornBy.Add("mage")`, `WornBy.Add("priest")`).

### A piece that hides its wearer from `who`

A wearable may keep its wearer off the `who` list of everyone who is not a wizard (docs/specs/who-and-visibility.md section 5): set `HidesFromWho = true;` in `Create()` (it is `false` unless you say so; it is a `protected virtual bool` on `/std/armor`, so a class may also override it).

```csharp
Slot = "head";
HidesFromWho = true;
```

That is **all** it does. The wearer is still in the room's list, still seen by `look`, still hears `tell` from anyone who knows the name, still shown link-dead if their connection drops, and still named when they speak. Wizards see them on `who` marked "(hidden)". The wearer's `score` says "You are keeping out of sight of the who list." and taking the piece off shows them again at once. Give such a piece a price that makes it a choice (the Deep Traveler's Hood, head slot, armour 0, costs 120 gold at Corwin Dray's in Southgate: a helm is cheaper and protects). `tests/lint_area.py` check 17 reports `HidesFromWho` on anything that does not inherit `/std/armor` and any value other than `true` or `false`.

### A consumable

`eat`, `drink` or `quaff` it. `UseVerb` is `"eat"` or `"drink"`; `HealAmount` is restored; `UseMessage` is shown to the user. The item is used up. Using it is a combat action like any other: its `Recovery` (default 0.5 time units) is part of the time before the user can act again, and a user who is still recovering has it queued for the next Ready Time (`stop` cancels). For anything stranger, override `OnUse(ObjectRef user)`.

```csharp
// File: /domains/example/potion.cs
// @inherit /std/consumable
public class ExamplePotion : Consumable
{
    public override void Create()
    {
        Name = "Example Potion";
        Ids.Add("potion");
        ShortDesc = "an example potion";
        LongDesc = "A vial of something red.";
        HealAmount = 20;
        UseVerb = "drink";
        UseMessage = "You drink the example potion. It tastes of cherries.";
        Recovery = 0.5;
        Value = 15;
    }
}
```

**A verb of the item's own.** An item that is thrown, spread or poured binds its verb in `Init()` with `AddAction` and asks its carrier to put it on the clock: `ThisPlayer()!.Call<bool>("UseCarried", Self)`. When the action resolves the item's `Consume(user)` is called, as for eating and drinking, so the item remembers what the command was aimed at. It needs `QueryUseVerb()` and `QueryRecovery()`, which a `/std/consumable` has.

### Coins

Picking up (or looting) coins adds the gold to the purse and the item disappears. Set `Amount`, or `AmountMin` and `AmountMax` for a random pile. Put them in a room with `AddSpawn`, or in a monster's `AddLoot`.

```csharp
// File: /domains/example/purse.cs
// @inherit /std/coins
public class ExamplePurse : Coins
{
    public override void Create()
    {
        Name = "Example Purse";
        Ids.Add("purse");
        ShortDesc = "a purse of coins";
        LongDesc = "A small purse that clinks.";
        AmountMin = 20;
        AmountMax = 40;
    }
}
```

### A find: treasure in a hidden place

**The rule: each character can take a find once and never again, and each new finder gets less than the one before, until nothing is left; it never refills.**

Use a find, not coins, for any treasure that sits in a secret place: coins placed with `AddSpawn` come back at every reset, so anyone can farm them. A find lies in the room and cannot be picked up; a character takes what it holds with the ordinary words (`get purse`, `take purse`, `loot purse`). Put it in a room with `AddSpawn`: the find object comes back if it is lost, but the treasure never does, because who has taken it is kept in the register `/secure/finds`, not in the room or the object.

Fields, all set in `Create()`:

| Field | Meaning | Default |
|---|---|---|
| `Gold` | gold for the first finder; 0 with an `ItemPath` makes a keepsake (below) | 0 |
| `FallOff` | percent of the one before's amount that each next finder gets, rounded down (0 to 99) | 60 (100, 60, 36, 21, 12, 7, 4, 2, 1) |
| `MinimumGold` | when the next finder's amount would be below this, the find is empty for everyone after | 1 |
| `ItemPath` | a file of an item that each finder receives, one each (a cloned item into the inventory; at their feet if they cannot carry it) | none |
| `ItemFinders` | how many of the first finders receive the item; 0 means every finder while gold remains (every character, for a keepsake) | 0 |
| `TakenShort`, `TakenLong` | what a character who has already taken it sees when they look at it | the short description and "(taken by you)"; a plain line |
| `TakenHere`, `EmptyHere` | the room's listing of it, a whole sentence, for a character who has taken it or found it empty ("A long oilcloth wrapping lies folded open here.") | "The short description lies here; you have taken what it held." / "... lies here, picked clean." |
| `EmptyShort`, `EmptyLong` | what a character who has not taken it sees, when nothing is left | the short description and "(picked clean)"; a plain line |
| `GoldLine`, `ItemLine` | what the finder is told; `%gold%` and `%item%` stand for the amount and the item | "You take %gold% gold from the (name)." and "You also take %item%." |
| `TakenLine`, `EmptyLine` | what a character is told who tries again, or who comes after it is empty | one plain line each |

The words `{` and `}` are for colour tags, so the two placeholders are written between percent signs.

**Descriptions follow the viewer.** `look` and the room's list call `Short()` and `Long()` with the looking character as `ThisPlayer()`, and the find asks the register what that character may take: a character who has not taken it, and for whom something is left, reads `ShortDesc` and `LongDesc`; one who has taken it reads the `Taken` pair; one who has not but would find it empty reads the `Empty` pair. So the description never promises coins that are gone. Write all three so that `Short()` reads in the room's list ("A mouldering purse is here.") and does not promise anything the other two states deny. Wizards see the full description while something is left, and take nothing.

**One file is one stash.** The register keys a find by the program path of its file (`/domains/example/old_purse`), taken from the object itself, so a find cannot name another's record, and two stashes in one room are two files. Renaming or moving the file makes a new stash that nobody has taken from; move a find only before it goes live. Changing `Gold`, `FallOff` or `MinimumGold` later changes what the later finders get (the register keeps who, not how much), never who has already taken it.

**Where it works.** The find must be a file in one of the trusted trees (`/std`, `/secure`, `/domains`, `/classes`, `/skills`, `/events`: the list of the event service), and its room too. A find under `/wiz` is refused: it pays nothing and records nothing. Wizards of any level may look but take nothing and are not recorded ("wizards make no history").

```csharp
// File: /domains/example/purse_room.cs
// @inherit /std/room
public class ExamplePurseRoom : Room
{
    public override void Create()
    {
        ShortDesc = "Example Purse Room";
        LongDesc = "A cramped cellar behind a loose stone, bare but for the scraps of an old camp. Someone hid a purse here.";
        Exits["north"] = "/domains/example/hall";
        AddDetail("camp,scraps,stone", "A few charred sticks and a loose stone, pushed aside.");
        AddSpawn("/domains/example/old_purse");
    }
}
```

```csharp
// File: /domains/example/old_purse.cs
// @inherit /std/find
public class ExampleOldPurse : Find
{
    public override void Create()
    {
        Name = "Old Purse";
        Ids.Add("purse");
        Ids.Add("old purse");
        ShortDesc = "a mouldering example purse";
        LongDesc = "A small leather purse gone green with age. The coins inside are still good.";
        TakenShort = "a mouldering example purse, emptied by you";
        TakenLong = "The purse you emptied lies slack on the floor. There is nothing more in it for you.";
        EmptyShort = "a mouldering example purse, slack and flat";
        EmptyLong = "A small leather purse, flat and open. Someone has been here before you, and nothing is left.";
        GoldLine = "You tip %gold% gold out of the purse into your hand.";
        Gold = 20;          // the first finder: 20, then 12, 7, 4, 2, 1, and then nothing for anyone
        FallOff = 60;       // the default
        MinimumGold = 1;    // the default
    }
}
```

An item along with the gold (the Cold Larder's chest gives sixty gold, less each time, and a healing potion to each of the first five finders):

```
Gold = 60;
ItemPath = "/domains/hollow/obj/healing_potion";
ItemFinders = 5;
```

A **keepsake** has no gold and no end: set `ItemPath` and leave `Gold` at 0. Every character may take one, once, however many come (the grave token in the Barrow's Tomb of the Seven Bowls, worth 15 gold, is one). `ItemFinders` can still limit it to the first few.

Behind the scenes (you do not call it): the find asks `/secure/finds` `Claim(character, Gold, FallOff, MinimumGold, hasItem, ItemFinders)`. The register checks the caller, works out the amount, records the character and saves its file, and only then answers with the gold, the item and a code; the find then pays and saves the character. See "Finds" in GAME_SYSTEMS.md for the order, and for what a crash can and cannot do.

### A key

A key is a plain item. A locked exit asks for any carried object that answers to the key id, so give the key that id (here `"key"`; use something more specific such as `"brass key"` when a level has several).

```csharp
// File: /domains/example/key.cs
// @inherit /std/item
public class ExampleKey : Item
{
    public override void Create()
    {
        Name = "Example Key";
        Ids.Add("key");
        Ids.Add("iron key");
        ShortDesc = "an iron key";
        LongDesc = "A heavy key with a square bow.";
    }
}
```

### Perishable items

Any item can spoil: set `SpoilSeconds` in `Create()` (0, the default, never spoils). The time it spoils is written into the item's own property `spoils` (Unix seconds) the moment it is made and saved with it, so it counts in real time, logged in or not, through a logout, a restart and a stack; a saved time can be kept or brought earlier but never pushed later than a fresh item's. Each perishable item has one call-out, for its next moment; an item that never spoils has none.

- **Freshness.** `look` adds "It is fresh." / "It has a few minutes left." (under a quarter of an hour) / "It is turning." (under a fifth of its time) / "It has spoiled." `QueryFreshness()`, `QuerySpoilsAt()`, `QuerySpoiled()`.
- **Spoiled.** Its holder is told once ("Your rabbit meat has spoiled."), not if it spoiled while put away. It is then named "a spoiled ..." (a type may say it better: override `SpoiledName` and `SpoiledPlural`), is worth nothing (so no shop takes it), is refused by `eat`, `drink` and `apply` and by every recipe, and never stacks with fresh ones. `SpoiledAfterSeconds` later (a day by default) it rots away. Override `Spoiled()` for anything more.
- **Stacks.** Two stacks of different ages still merge; the merged stack takes the earlier time (a stack spoils when its oldest piece does), and split halves share it.
- **Refusing a use.** `QueryUseRefusal(verb)` returns why the thing cannot be eaten, drunk or applied with that verb, or ""; raw meat says "You would rather cook it first." Override it for your own.
- **Testing.** Trusted code (and so a wizard's tool in a domain) can call `SpoilNow()`.

### Quality and stacks

Every item has a **quality** and a **quantity**, kept with it wherever it is saved (a character's inventory, the lost-property store). Quality is a number from 0 to 5, `Item.Poor`, `Common` (the default), `Fine`, `Excellent`, `Masterwork`, `Legendary`; players see it as a word in front of the name ("a fine wolf skin", nothing for Common) and can type it (`drop fine skin`). An item's worth is `Value` times the quality's multiplier, rounded and at least 1: Poor 0.5, Common 1, Fine 1.5, Excellent 2.5, Masterwork 4, Legendary 8. The table is `Item.QualityMultipliers` and `Item.ValueFor(value, quality)`; nothing else should hold those numbers. Shops pay half of that per item.

**Quality on weapons and armor.** For something worn or wielded, quality is more than worth:

| Quality | A weapon's damage | A body piece, helm or shield | A caster's weapon |
|---|---|---|---|
| Poor | -1 to the most | nothing | nothing |
| Common | as its file says | as its file says | as its file says |
| Fine | +1 to the most | +1 maximum Vitality | nothing |
| Excellent | +1 to both | +2 | +1 to its attribute |
| Masterwork | +1 to the least, +2 to the most | +3 | +2 |
| Legendary | +2 to both | +3 | +2 |

It never changes to hit or `ArmorValue`. A **caster's weapon** is one whose `AttributeBonus` gives Insight or Spirit: its quality adds to that attribute (the greater, if it gives both) and leaves its damage alone. A worn piece with `ArmorValue = 0`, and any trinket, gains nothing. Write a file's numbers as they are at Common; `QueryDamageMin()`, `QueryDamageMax()`, `QueryMaxVitalityBonus()` and `QueryAttributeBonus(name)` answer with quality included, and so does `appraise`; `look` says what the workmanship adds. A piece whose numbers are already set for a quality of its own says `QualityCounts = false;` in `Create()`. The steps are one table in `/std/item`. `tests/gear_quality_test.py`.

**A maker's mark.** Something crafted can carry the name of whoever made it: `look` and `appraise` end with "Made by Ann.", for as long as the thing exists. The mark is the property `maker` (`QueryMaker()`), saved with the item and set only by trusted code. Who gets one is the game's to say: the world setting `CraftMarks` names a program, and the crafting daemon calls its `CraftMark(who, recipeId, quality, count)` once for every craft that succeeds, before the work is handed over. It answers with the name to put on the work, or `""` for none; it may also use the call to count work done. Only things that do not stack are marked, since a property would keep two stacks apart. It should check that its caller is `/secure/crafting`. `tests/gear_quality_test.py`.

A **material** is stackable: set `Stackable = true`. A stack is one object with a quantity: "3 wolf skins". Two stacks merge when they come to rest in the same place if they are of the same file and quality (and have the same properties, below), and never otherwise. Commands split them: `get 3 skins`, `get all skins`, `drop 2 fine wolf skin`, `give 2 skins to Ann`, `buy 5 skins`, `sell 3 skins`. The plural is the short description without its article plus "s" (or "es"); set `Plural` when that is wrong. Every name in `Ids` also answers in the plural with an "s" or "es". Eating or drinking a stackable consumable uses one. Items that are not stackable behave as they always have.

```csharp
// File: /domains/example/pelt.cs
// @inherit /std/item
public class ExamplePelt : Item
{
    public override void Create()
    {
        Name = "example pelt";
        Ids.Add("pelt");
        ShortDesc = "an example pelt";
        LongDesc = "A soft grey pelt.";
        Value = 4;
        Stackable = true;
        // Plural = "example pelts";  (only when the default is wrong)
    }
}
```

**Working with quality and quantity in code.** Every object that derives from `/std/thing` (items, NPCs, creatures, corpses, and later stations and resource nodes; not rooms, which derive from `MudObject` directly) has these helpers, as protected functions:

| Helper | Does |
|---|---|
| `CreateIn(path, count, quality, container)` | Make count items at a quality in a container in one call: one stack for a stackable file (merged with a matching stack there), otherwise count objects (at most 100). Returns the object holding them, or null if refused. |
| `TakeFrom(container, count, ob => test)` | Destroy count items that pass the test, splitting the last stack. All or nothing: false, and nothing taken, if there are fewer. Give a fourth argument to move them to another container instead. |
| `CountIn(container, path)` | How many of a file a container holds, by quality: a `Dictionary<int, int>` from quality to count. |
| `MovePortion(item, n, destination)` | Move n of a stack (all of it for n at or above its quantity) and merge them there. |
| `QuantityOf(ob)`, `Describe(ob, n)` | A stack's quantity (1 for anything else); how n of it read ("2 fine wolf skins"). |

On an item, from other code: `QueryQuality()`, `QueryQualityName()`, `QueryQuantity()`, `QueryStackable()`, `QueryValue()` (one item, quality included), `QueryBaseValue()`, `QueryTotalValue()`, `SetQuality(q)`, `SetQuantity(n)`, `Split(n)` (returns the part split off, put beside it), `Settle()` (merge with a matching stack nearby; call it after moving a stackable item with `MoveObject` yourself), and named text properties for later systems, `QueryProperty(key)` and `SetProperty(key, value)` (at most 16, 256 characters each; stacks with different properties do not merge). The setters return false if refused: code in a wizard's home (`/wiz/...`) may change only items that are themselves under `/wiz`.

```csharp
// In an NPC, an item or a station: hand a player three Fine wolf skins, then take two skins of any quality back.
CreateIn("/domains/test/wolf_skin", 3, Item.Fine, player);
var tookThem = TakeFrom(player, 2, ob => ob.ProgramPath == "/domains/test/wolf_skin");
var fine = CountIn(player, "/domains/test/wolf_skin").GetValueOrDefault(Item.Fine);
```

A file that uses `Item.Fine` and the other names needs `// @use /std/item` (an item file already has it through `@inherit`). A shopkeeper can sell a quality with `AddStock(path, price, quality)`; the price shown is the listed price times the multiplier.

## Light

Every room has a light number: its `Light` (default 1, "lit") plus the light of every lit source in it (a torch carried in, a wall lantern, a Glow on someone there), clamped to -3..3. **1 or more is lit, 0 is dim, -1 or less is dark.** A lit room is as it ever was. Design and numbers: `docs/specs/light.md` (in the game repository); measured balance: `docs/BALANCE_LIGHT.md` (in the game repository).

- **A dim room**: `Light = LightDim;` (0). Players fight at -1 to hit (-2 with a bow), notice you 10 points less, and harvest and craft a little worse. The room says "It is dim here."
- **A dark room**: `Light = LightDark;` (-1), and **give it `DarkDesc`** (what a player who cannot see feels or hears: a sentence about water, cold stone, the smell; no exits, no creatures, no items). In the dark a player sees no exits except the ways they know (the way they came in, and any they have used from the room), no creatures (they are "Someone" and "Something"), no items, cannot get, loot, read, craft, harvest, skin or shop, fights at -3 (-6 with a bow) against a creature that sees in the dark, and can still `kill something`. `LightBlack` (-2) is a room too dark for a torch to lift (a torch makes it dark still, a lantern makes it dim, and a lamp carried by a creature, or its being put out, moves it between those); `tests/lint_area.py` check 16 allows `Light` from -3 to 1 and an ERROR for a dark room with no `DarkDesc`, and warns about a shop in a room below 1 and a wall light in a `Wet` room.
- **Lighting a dark room for good**: spawn a wall light: `AddSpawn("/domains/hollow/obj/wall_lantern")` (+1; a table lamp is the same). A wall light is furniture (`/std/wall_light`, cannot be taken) and lights its room as long as it stands. A base 0 room with a wall lantern is lit; a base -1 room with one is dim.
- **`Wet = true;`** puts out a lit light that is dropped (or thrown, or otherwise put down) in the room ("The torch hisses out in the water."), a lantern too. A light that is carried through a wet room stays lit: the water is at the ankle, not over the hand. Use it for water you can wade in.
- **A creature that hunts by feel**: `Feel = true;` in its `Create` (the tag `feel`, of the senses family). Whether it notices a sneaking Scout then ignores the light altogether: no help from the dark, and no penalty for a light the Scout carries. It does not change how it fights (that is `DarkSight`).
- **A creature that carries a light**: clone a `/std/light_source` into the creature and call its `Consume` and `Douse` from the creature's own code (the light's rule is that the caller is the carrier, and a monster is a carrier like any other). The light counts in the room it is in while it is lit. When its carrier dies, what it carries falls into the room as it was (a lit light stays lit), so a creature that must not leave a burning light puts it out in its own `Die` before calling `base.Die`. A builder may override `Noticed(other)` to put it out when a stranger arrives with a lit light of their own.
- **A creature that cannot see in the dark**: `DarkSight = false;` in its `Create` (every `/std/monster` has `DarkSight = true`, so only the rare cave toad suffers the penalties). It fights, and notices a sneaking Scout, as a player does.
- **A light item**: inherit `/std/light_source` and set `LightValue` (1 torch, 2 lantern), `Capacity` (seconds of burning), `WarnAt` (seconds left when it says so), `Noun`, and `Lantern = true` if it can be refilled from a flask of lamp oil (`/domains/hollow/obj/lamp_oil`, 30 minutes). A light is never saved lit: it is out when the player returns. `light THING` is a quick action; `extinguish` and `put out` too; water puts torches out.
- **Never call** `/secure/light` from a wizard's object: `AddSource`, `NoteGlow` and `SetTestBurnScale` check their caller. A wizard's own lamp lights only its own workshop, never a real room, and a source's value is clamped to +3.
- **Search** will use `Room.LightSearchModifier(searcher, byFeel)` (dim -2, dark -5; searching by feel costs nothing): see the NOTES in the search spec; the hook is not connected yet.
- Prompt token `{light}` and `score` show the room's light to the player; GMCP `Room.Info` carries `light`.

## Crafting

The full reference, with every number and the launch recipes as data, is `docs/CRAFTING.md` (in the game repository). The builder's part in brief:

- **A material** is an item file (inherit `/std/material`: names, value, nothing else) and one line in a table under `/crafting`: `Material("honey", "/domains/hollow/obj/craft/honey", "sweetener")` (id, file, categories). Without the line it is not a material.
- **A creature with a skin, blood or meat** declares `public string Skin { get; set; } = "wolf";`, `public string Blood { get; set; } = "wolf";` and `public string Meat { get; set; } = "wolf";`, and its kind has a line in `/crafting/beasts.cs`: `Beast("wolf", "Wolf", 6, 4, 4, meat: 2, pieces: 2, part: "pelt")` (kind, name, skin value, blood value, difficulty; then the value of a piece of meat, how many pieces `butcher` takes from a corpse (0: no meat), and the word the skin is called by, "hide" or "pelt", where "skin" is wrong). Skins, bloods and meat are the generic `/std/skin`, `/std/blood` and `/std/meat`; no file per creature. The skin's material id stays `wolf_skin` whatever it is called, and it still answers to "skin". Meat is the material `wolf_meat`, in the categories `meat` and `wolf`; one creature may give a different number of pieces with `public int MeatPieces { get; set; } = 2;` (1 to 10; a young bear fewer than a grown one). `butcher` uses the tool and proficiency of the game's `Gather("butcher", ...)` line.
- **A tool**: inherit `/std/tool`, set `ToolType` ("skinning knife", "bleeding kit", "harvest sickle"); its quality is the item quality.
- **A station**: inherit `/std/station`, set `StationKind` ("herbalist table", "tanning rack", "workbench", "cooking fire"), place it with `AddSpawn`.
- **A node's yield**: `Yield("berry bush", "blackberries", 1, 2)` in a table (node kind, material, weight, units).
- **A recipe**: a chain in a `/recipes` file (inherit `/std/recipe_set`): `Recipe("id", "Name").Needs("healing_herb").NeedsAny("berry", 2).At("herbalist table").Skill("herbalism", "novice").Makes(path or material id).Discovery("known")`. At most three kinds of ingredient.
- **A crafted consumable**: inherit `/std/crafted`, set `UseVerb` ("eat", "drink", "apply") and any of `RestoreVitality`, `RestoreEndurance`, `HealPerTick` + `Ticks` + `TickSeconds`. Quality scales them.
- **Organs**: `Beast("viper", "Viper", 4, 3, 5, organs: "venom_sac")`: material ids (up to four) that a corpse gives to `butcher`, one of each, beside its meat or instead of it. The creature needs its `Meat` line all the same.
- **Work to a pattern**: `.ByName()` makes a recipe that is taught and then made by name (`craft long sword`), and that `combine` never finds. Such recipes may share their ingredients in different amounts: a dagger from one bar and leather, a sword from three. Without it, one set of materials makes one thing, and a second recipe of the same set is refused as a clash. A `secret` recipe cannot have it, because nobody could learn it.
- **A recipe with a condition or a risk**: `.Overseer("/domains/example/brewing")` names a program of the game that has a say in it. The daemon asks it `CraftRefusal(who, id, station)` ("" or why not), `CraftRisk(who, id, station, points)` (the percent chance that the work fails and the ingredients are lost), `CraftExtra(who, id, station)` (more units), and tells it `Crafted(who, id, station, worked)`; a method it lacks counts as nothing to say. `recipe NAME` shows the refusal and the risk.
- **A travelling station**: an item with `public bool IsStation() => true;` and `public string QueryStationKind() => "cooking fire";` serves whoever carries it. A station that stands in the room is used first.
- `brew` is another word for `craft`.
- **A trainer**: inherit `/std/trainer`, `AddLesson("recipe_id", price)`; it is also a shopkeeper, so `AddStock` lines make the same NPC a supplier. **A book**: inherit `/std/recipe_book`, `Teaches.Add("recipe_id")`. **A quest reward**: `LoadObject("/secure/crafting").Call<string>("Teach", player, "recipe_id")`.
- **A vendor of materials**: `AddStock(path, price)`; generic skins and bloods by record: `AddStock("/std/skin?p.kind=rabbit", 3)`. Never below the material's value. Goblin Blood cannot be stocked.
- **Pricing**: an output's value times its count at most about 60% of its ingredients' values. Run `python3 tests/craft_sim.py`.
- Every class name in the mudlib must be unique. After editing a data or recipe file, `update` it; the daemon notices within five seconds and writes what it loaded, and any problem or clash, to the driver log.

## Keeping data

Content cannot write files, but a domain (the directory under `/domains`, such as `/domains/parlour/`) can keep small strings in two places. Keys are lower-case letters, digits, `.`, `_` and `-`; an empty value removes a key; every call that is refused returns `false` (or `null`) and changes nothing.

**On a character, saved with them** (a player's score at a parlour game): keys must begin with your domain's name and a dot.

```
var player = ThisPlayer();
var best = int.TryParse(player.Call<string>("QueryKeepsake", "parlour.best"), out var b) ? b : 0;
if (score > best) player.Call<bool>("SetKeepsake", "parlour.best", score.ToString());
```

**For the whole domain, across every player and restart** (an all-time score list), in `/secure/domaindata`, which saves it in its own file: the store is always your domain's own, so keys need no prefix.

```
var data = LoadObject("/secure/domaindata");
var list = data.Call<string>("Query", "halloffame") ?? "";
data.Call<bool>("Set", "halloffame", list == "" ? entry : list + ";" + entry);   // also Keys(): your keys
```

The domain is always that of the object that calls (its program path), never an argument: `/domains/parlour/...` reaches `parlour` and nothing else; the engine's own code may use any. Limits: a keepsake value is at most 256 characters, its key at most 64, at most 16 keys per domain on one character; a domain-data value at most 4,000 characters, its key at most 48, at most 32 keys per domain and 1,000,000 characters in the whole file. Nothing from sandbox space gets in or out: a wizard's code is refused both ways, and so is a real object used in a workshop or on a character in the workshop. Players never see either store. A level 10 wizard inspects a domain's data with `domaindata [DOMAIN [clear KEY|all]]`; keepsakes go with the character's save file.

## Sending data to a client

A client that speaks GMCP (Mudlet, for one) can draw a panel from data your content sends it: a card table sending a player's hand. `/secure/gmcp` sends it for you, under your domain's own name: from `/domains/parlour/` the package is `Game.Parlour.<Name>`, `<Name>` one to thirty-two letters.

```
var data = new Dictionary<string, object?> { ["cards"] = new List<object?> { "7h", "Qs" }, ["pot"] = 12 };
var sent = LoadObject("/secure/gmcp").Call<bool>("Content", player, "Hand", data);   // Game.Parlour.Hand
// false: refused, a limit passed, or the client has no GMCP or did not ask for "Game"
```

The data is plain: strings, `int`, `long`, `double`, `bool`, `null`, and `List<object?>` and `Dictionary<string, object?>` of those; the driver writes the JSON. The domain comes from the object that calls, never from an argument, so content can send neither the engine's packages (`Char`, `Room`, `Comm`, `Core`) nor another domain's. It reaches only a player in the calling object's room (in the room itself, or carrying the object). Limits: 8 KB of data once encoded, lists and maps six deep, 1,000 values; at most ten content packages a second to one player, from all content together, and **the rest of that second is dropped without a word** (send the whole state, not a stream of changes). A client gets content packages only if it asked for `Game` (`Core.Supports.Set ["Game 1", ...]`) or sent no list at all. In your workshop the same code sends under the name of its directory (`/wiz/<you>/parlour/` sends `Game.Parlour.<Name>`, as it will once published) and reaches only you, in your own workshop.

## Offering a choice

`/secure/picker` shows a player one numbered list and takes the answer, so that every choice in the game looks and works the same (a shop's `browse` and a trainer's `ranks` use it). While a list is open the player's bare numbers, `help N` and `cancel` belong to it; every other command runs as usual and leaves the list open. Numbers only: letters are commands.

```
A choice. Choose one:
  1. First option     One line about it.
  2. Second option    One line about it.
Type a number to choose, or help 1 or help 2 to read more. cancel closes this.
```

Your code (any object in the game's own trees, not a wizard's sandbox) opens one with a single call, and the picker later calls a public function of the same object with the player and the id of the option:

```csharp
var picker = LoadObject("/secure/picker");
var options = new List<Dictionary<string, object?>>
{
    //                         id        label    one line        longer help (or "")   confirms  what it costs (or "")
    picker.Call<Dictionary<string, object?>>("MakeOption", "stone", "Stone", "Heavy and slow.", "Stone armour turns blows but tires you.", false, "")!,
    picker.Call<Dictionary<string, object?>>("MakeOption", "glass", "Glass", "Light and brittle.", "", true, "It costs 50 gold")!,
};
//                                  player  title            options  function    room (or null)  said when it closes unanswered
picker.Call<bool>("Open", player, "A choice of skin.", options, nameof(Chosen), Environment(player), "The mason stops waiting.");

public bool Chosen(ObjectRef player, string id)
{
    var from = PreviousObject();                                             // only the picker may call this
    if (from == null || from.IsClone || from.ProgramPath != "/secure/picker") return false;
    // ... do it. true: chosen, the list closes. false: refused (say why): the list stays open.
    return true;
}
```

- A title that does not end in a colon gets " Choose one:" added. An option may also carry `["detail"]`, lines shown under it in the list (a trainer's requirements).
- `Open` returns false, showing nothing, when it is refused: the caller is not trusted, the player is a creature or not in play, there are no options or more than 40, two options share an id, or the room is not the player's. Show the plain text instead, as the shop does.
- An option that confirms is taken only when its number is typed a second time ("You have chosen X. {cost}. Type N again to confirm, or another number to change your mind."); a different number moves the pending choice.
- One list is open per player: opening another closes the first. A list closes when an option is taken, on `cancel`, after `PickerIdle` seconds (120) without an answer, when the player quits or loses the link, and, if you gave a room, when the player leaves it. The line you gave is said after the idle time or on leaving the room.
- Only the object that opened a list is called back; check in that function that the picker is calling.
- `choices` lists what a character has waiting and opens the first. Register a waiting choice with `picker.Call<bool>("Register", player, id, nameof(Reopen))`: `Reopen(ObjectRef player, string id)` opens its list again and returns true, or returns false when it is no longer waiting. A waiting choice survives its list closing or being replaced; it is kept in memory only, so register it again at login.
- A wizard's own object may offer a list only to that wizard, in their workshop.
- Clients get `Client.Choice` (`id`, `title`, `options`: `n`, `label`, `line`, `confirm`, `help`) when a list opens and `Client.Choice.Close` (`id`, `reason`: `taken`, `cancelled`, `idle`, `left` or `replaced`) when it closes; list `Client.Choice 1` in `Core.Supports.Set` to get them.
- A table or room that binds a bare number as its own verb is tried before the picker (the picker's numbers are bound at login, the oldest), and a handler that answers false for a player who is not at the table lets the number reach the picker.

## A card table

A game for several people at one table in a room (cards, dice, anything played in turns) inherits `/std/card_table` (itself an item that cannot be picked up). It holds no rule of any game; it gives a game the parts every such table needs, so that the game is only its rules. `tests/card_table_test.py` has a small fixture game, High Card, that uses every part.

```csharp
// @inherit /std/card_table
public class ParlourHighCard : CardTable
{
    public override void Create()
    {
        base.Create();                                   // the table's random generator and package numbers
        Name = "high card table"; Ids.Add("highcard");
        GameName = "High Card";                          // in the table's lines and in every package ("game")
        MaxSeats = 5;                                    // the waiting list counts against it
        TableWords = new[] { "highcard", "high card" };  // "join highcard" where another table shares the room
        // PanelTable = "Table"; PanelHand = "Hand"; PanelOver = "Over"; PanelGone = "Gone";   the package names (these are the defaults)
    }
    protected override bool HandInPlay() => on;          // while true, a join waits for the next hand and the seated cannot stand up
    protected override Dictionary<string, object?> BuildTable(string forKey, string seat) => ...;   // the public state
    protected override Dictionary<string, object?>? BuildHand(string key) => ...;                   // one seated player's own data (optional)
}
```

**What it gives.**

| Part | What |
|---|---|
| `join`, `unjoin`, `watch`, `unwatch` | The commands, with their lines. `Seated` (in the order of play), `Waiting` (joined while a hand was on) and `Watchers` are the game's to read. `SeatWaiting()` at the start of a hand brings the waiting in (those gone lose their place). Override `JoinRefusal`, `Joined`, `UnjoinRefusal` (by default: refused while `HandInPlay()`), `Unjoined`. |
| Two tables in one room | A verb the tables share (the four above, and any of the game's own that call `Addressed(ref args, atThis)`) is answered by the table that its first word names (`TableWords`, taken off the arguments); without one, by the table the person is at; with only one table in the room, always. Anything that answers to `game` counts as another table too. A bare `join` with two tables and no seat at either is left to the other table's own commands, or gets `What?`. Once addressed, a table answers a refusal itself (`Refuse(message)`: written, and the command taken), so that another table's handler of the same verb, tried next, cannot act on it. A game's own shared verbs should do the same. |
| Someone gone | Every few seconds the table looks for its people; one who has left the room, quit or lost the link for a minute (the grace) loses the seat. In a hand, the game's `TakenOut(key)` is called first, to take their part out (their cards, their turn). Onlookers who walk away are dropped. |
| The turn clock | One clock: `StartClock(seconds)` (replacing any running), `StopClock()`, `ClockLeft()` (whole seconds, for the client data), and the game's `ClockRanOut()`. Betting windows, move times and the pause between hands are all this clock. |
| Client data | `Changed()` after anything that changes the table; the sending is done once, 50 ms later: the table package (`BuildTable`, with `you`, `seat`, `event` and `game` added) to the seated, the waiting and the onlookers; the hand package (`BuildHand`) only to the seated player whose own key built it, checked against the body it goes to; `Over(data, line)` once when a hand ends; a gone package (`reason`: `unjoined`, `unwatched`, `removed`, `closed`) to someone no longer at the table but still in the room. Every package has a rising `seq` and the game's name. `Note(line)` keeps a line for the table's `event` (override `NoteWorthy` to leave some out). At most one send each 300 ms, and never more than eight packages to one person in a second (the engine's limit is ten, for all content): the table waits and then sends the whole current state. |
| Keepsakes and the store | `ReadKeepsake`, `WriteKeepsake`, `ReadInts(body, key, n)`, `WriteInts(body, key, values)` (numbers kept as `a:b:c`), `ReadStore`, `WriteStore`. The domain is the game file's own (the program that inherits the table), so a game under `/domains/parlour/` keeps `parlour.*` keys and the parlour store ("Keeping data"). |
| The Chronicle | `ReportEvent(key, eventId, subject)`: `/secure/events` `Report` for one person at the table (a wizard makes no history). |
| Randomness | `Next(n)` and `Shuffle(list)`: the table's own small generator, which the test hook can fix. |
| The test hook | `TestHook(what, arg)`, only for a level 10 wizard's command (no sandbox code on the stack): `seed N`, `grace MS`, `clock PERCENT` (every delay of the clock scaled), `panel GAP BUDGET`, `seats` (`seated|waiting|watching`), `clockleft`, `reset`; anything else goes to the game's `GameHook(what, arg)`, and `reset` also calls `GameReset()`. |
| A house player | `HouseKey` (and `HouseName`) for a seat that is no person: it is sent nothing, never taken out, and named by `Nm(key)` as the house. |

## A maze

A maze is one file that holds the whole maze as data; its rooms are made from it and have no files of their own. A maze at `/domains/x/warren.cs` (it inherits `/std/maze`) has its rooms at `/domains/x/warren/r1c1`, `/domains/x/warren/r2c3` and so on: the directory named after the maze file, beside it, which holds **no files** (a file there would stand in for a room; the lint reports one). When something asks for such a path, the driver finds no file and asks the master, which asks the register of mazes (`/secure/mazes`); the answer is a room of `/std/maze_room`, named by the path. So a maze's room is an ordinary loaded room: exits, `goto`, a player who quits in it and comes back, spawns, generators and wanderers, the area and the Chronicle all work with its path. Only files under `/domains` can be mazes (never a wizard's home).

```csharp
// @inherit /std/maze
using LesMudOS.Mudlib;

public class Warren : Maze
{
    protected override void Define()
    {
        Name("The Warren");                       // for wizards and the lint
        Level(
            "14,10,12",                           // one string a row, top (north) to bottom; numbers separated by commas
            "5,0,5",
            "3,42,9");
        Entrance(cell: "r1c1", dir: "west", room: "/domains/x/burrow");   // r1c1's west (8) leads out to a real room ...
        Exit(cell: "r3c2", dir: "down", room: "/domains/x/den");          // ... which must have its own exit back to the cell
        Light(1);                                 // a maze is dark unless it says otherwise; Dark() says it again
        Shape("corridor", "A tunnel", "The tunnel runs on, close and low.", "The tunnel runs between rough walls.");
        Shape("+down", "", "A shaft drops away into the dark.");
        Detail("walls,wall", "Packed earth, scored by claws.");
        Smell("Damp earth."); Sound("Something scratches far off.");    // the rooms' DarkDesc
        Cell("r3c3").Short("A quiet corner").Long("The tunnel ends in a corner where the air is still.").Item("/domains/x/obj/bone");
        Cell("r1c3").Block("south", "Roots as thick as an arm close the way south.");
        Spawn(2, "/domains/x/mob/rabbit");        // anywhere in the maze, topped up every ResetSeconds
        Wanderer("/domains/x/mob/stoat", range: Self);   // walks the whole maze
    }
}
```

**The numbers.** Each cell is the sum of its openings: **north 1, east 2, south 4, west 8, up 16, down 32**; 0 is solid rock, where no room is made. 14 is east, south and west; 42 is east, west and down. Up leads to the same row and column on the level above (the `Level` before it in the file), down to the level below. Cells are named `r{row}c{col}` from 1; in a maze of more than one level the level comes first: `l2r1c4`.

**Openings must match.** North of one cell needs south of the cell above, east needs west, up needs the down of the level above. A one-way passage is made on purpose: `Cell("r2c1").OneWay("north", because: "a drop you can climb down but not up")` (the cell has the opening, its neighbour has no way back). An opening off the edge of the grid (or up from the first level, or down from the last) must be used by an `Entrance` or an `Exit`; the two are the same, `Exit` is a name for the one you think of as the far end, and a maze may have several of each.

**How a room reads.** By the shape of its openings on its level: one is a `deadend`, two opposite a `corridor`, two at a right angle a `bend`, three a `junction`, four a `cross`; stairs up and down add a sentence (`+up`, `+down`). `Shape(kind, short, long, long, ...)` gives the lines; each room takes one long, chosen by a hash of the maze's path and the cell, so a room always reads the same and two neighbours seldom match. A shape you do not write has a plain default. A cell's own `Short` and `Long` replace its shape's; details are the maze's, then the cell's.

| Member | What |
|---|---|
| `Level(rows...)` | One level (or `Generate`: "A generated maze" below); call it once a level, the first is the top. At most 30 by 30, and 9 levels. |
| `Entrance(cell, dir, room)`, `Exit(...)` | A link to a real room, which must have its way back to the cell. |
| `Shape(kind, short, longs...)` | `deadend`, `corridor`, `bend`, `junction`, `cross`; `+up`, `+down` for the stair sentence. |
| `Detail`, `Smell`, `Sound`, `Light(n)`, `Dark()` | For every room of the maze. Never `Safe` as a whole. |
| `Cell(id)` | `.Short`, `.Long`, `.Detail`, `.Item(path)` (put back at reset), `.Spawn(path, n)`, `.Hide(id, path, difficulty, names, foundLine)` (as `HideItem`), `.OneWay(dir, because)`, `.Block(dir, message)` (as `BlockExit`), `.Safe()`. |
| `Spawn(n, paths...)` | Creatures anywhere: each is put in a cell chosen by `Seed` and the count of resets; the maze tops them up every `ResetSeconds` (300) once one of its rooms has loaded. |
| `Wanderer(path, range: Self)` | Placed and kept as `Spawn`'s. It walks the maze if its own file calls `SetWander` and leaves `WanderRange` empty: its range is then the rooms of the directory it stands in, which is the maze. A generator can use a maze's rooms too (`DefineRange("warren", "/domains/x/warren/*")` in the area). |

The rooms take their area from the maze file's directory (`/domains/x/area.cs`). `update /domains/x/warren` recompiles the maze and rebuilds every room of it that is loaded, with the people in them; `update` of one room rebuilds that room. A mistake in the grid itself (rows of different lengths, levels of different sizes, a number above 63, a `Cell` or a link on a cell that is not there) stops the maze from loading, and none of its rooms can be made: the error says why. Anything else (an opening with no way back, a cell nobody can reach) does not stop it; `QueryProblems()` on the maze lists it, and the lint (check 22) reports it as an error: every opening matched, every cell reachable from an entrance and an entrance reachable from every cell (a warning past a `OneWay`), the links' rooms exist and lead back, no file in the maze's directory, the spawn and item paths exist, and a wanderer that does not call `SetWander`. The lint also counts a maze's rooms as rooms that exist, so a real room may lead into one. `tests/maze_test.py` has small fixture mazes that use every part.

### A generated maze

A maze can be made for you in place of being drawn: `Generate` instead of `Level`.

```csharp
protected override void Define()
{
    Name("The Drifts");
    Generate(rows: 8, cols: 10, levels: 1, seed: 2000);
    Braid(30);                                // about 30 in every 100 dead ends are opened into loops
    Reshape(days: 1);                         // new passages every day, while nobody is inside
    Entrance(cell: "r1c1", dir: "west", room: "/domains/x/gate");
    Exit(cell: "r8c10", dir: "east", room: "/domains/x/den");
    Cell("r5c5").Short("A wide place").Item("/domains/x/obj/bone");
    // Shape, Detail, Spawn, Wanderer and the rest as for a drawn maze
}
```

| Member | What |
|---|---|
| `Generate(rows, cols, levels, seed)` | A grid of that size, at most 30 by 30 and 9 levels (`levels` and `seed` are 1 if left out). The same seed makes the same maze in every run. Every cell is a room, and there is exactly one way between any two. |
| `Braid(percent)` | The share of the dead ends that are joined to a neighbour, which makes loops: 0 (the default) none, 100 all of them. |
| `Reshape(days)` | New passages every so many real days (1 if left out), counted from midnight UTC. |

- **Links and cells.** Every cell exists and is joined to every other whatever the seed, so `Entrance`, `Exit` and `Cell(...)` may name any cell of the grid. A link must be on the edge, and its opening is made for it. A cell's own `Long` should not say where the passages go. `OneWay` and `Block` are refused, because the opening they name may not be there.
- **Reshaping** never happens with a player inside, nor with the body of one whose connection dropped: the maze looks every minute, and takes its new shape once it is empty. The rooms are not rebuilt. What lies in them, and the creatures, stay where they are; only the openings and the text that goes with the shape change. The shape is worked out from the seed and the date, so nothing is saved and a restart does not change it; a character who quit inside comes back to the same cell, whose passages may be new.
- **Seeing it.** `QueryRows()` on the maze gives the present grid in the numbers of `Level`, which can be pasted into a `Level` to keep it. `TryReshape()` takes the new shape at once if one is due and the maze is empty.
- **Lint** (check 22) reads `Generate`, `Braid` and `Reshape` as plain whole numbers, and checks the links, cells and spawns as for a drawn maze.

## What people know

Without any of this, a person answers `ask NPC about X` from the topics typed into their own file (`AddTopic`). Lore adds a **shared table of subjects**: a fact is written once, with a rule for who knows it, and every person who should know it answers with it. It changes nothing for a game that has no table: a person's own topics always come first, and a question nobody has an answer for ends in the person's own shrug, as before.

Knowledge is **bound to a place and to a kind of person**. Who knows a subject is decided by the person's **home** (where they live, not where they stand) and by their **groups** (what sort of person they are), with an exception for any one person either way. A person of one area need not know another area's lore; children can be left out of an answer; one particular child can know it anyway.

### The answer order

For `ask NPC about X` (and the question words below):

1. The person's own topics (`AddTopic`), exactly as before. A match answers and stops.
2. `Taciturn = true`: the person answers only from their own topics; the shrug.
3. The lore subject for X: the best key across every row, matched as topics are (exact; else the longest key found in the words; else a key that contains the words, three letters or more). None: the shrug.
4. `DoesNotKnow` names the subject (a key or the row's id): the shrug. `Knows` names it: skip to 6.
5. Who knows: the person's home is inside a scope the row names (or its default reach), none of their groups is in `Except`, and, if the row has `Only`, one of their groups is in it. If not, but their home is inside a `Heard` scope (and the group rules allow it), the heard line is the answer. Otherwise the shrug.
6. The asker: a row with `Asker` needs that the asker does not meet answers with its `Refuse` line, or the shrug.
7. The answer: the line for the question word if the row has one, else `Answer`; spoken by the person; into the asker's quest journal if the row has `Quest`.

Two rows with the same key: the one whose reach is the **most specific that includes the person** wins (a room, then an area, then a region, then the world; a person's `Knows` counts above all of them). The winner's groups then apply, so a narrow row's `Except` is never passed by a wider row. A hand-written row beats a generated one of the same reach.

The shrug is `Name shrugs. "I can't tell you anything about that."` unless the person has `Shrug("Dunno, mister.")`, which is then spoken as their own line.

### A table

A table is a file under `/lore` that inherits `/std/lore_data`. It has no code, only rows. The folder is found by listing, like `/crafting`, and checked again every few seconds, so a new file needs no list; an edited file is picked up after `update`. One file per area is the convention, plus one for what everyone knows.

```csharp
// @inherit /std/lore_data

/// <summary>What the people of Hubtown know.</summary>
public class HubtownLore : LoreData
{
    public override void Create()
    {
        // Known to the people of the area of the place it is about (the default), and heard of in the rest of the region.
        Subject("gilded pot,the pot,pot")
            .About("/domains/hub/inn")
            .Answer("The Gilded Pot? Best stew for a mile.")
            .Where("North of the square, under the lamp.")
            .Heard("region", "In Hubtown, I think. Never been.");

        // Closed to children, open to anyone else in Hubtown.
        Subject("brass door,speakeasy")
            .Known(Area("Hubtown"))
            .Except("child")
            .Answer("Down the alley, behind the tannery.");

        // Only thieves and guards; and only an asker who has started the quest.
        Subject("fence,stolen goods")
            .Known(Area("Hubtown"), Area("The Drains"))
            .Only("thief,guard")
            .Answer("There is a man under the bridge who does not ask where things came from.")
            .Asker(quest: "the-bridge 1")
            .Refuse("Never heard of any such thing.");

        // Everyone in the region knows the town.
        Subject("hubtown,the town").Known(Region("Vale")).Answer("Hubtown is the town on the river.");
    }
}
```

| Member of a row | Meaning |
|---|---|
| `Subject(keys)` | the words it answers to, comma-separated, lower-cased |
| `.About(path)` | the room or person it is about; the area of that place is the default reach (nobody outside the area knows it unless the row says so) |
| `.Known(scopes...)` | who knows it, by home: `Room("/path")`, `Area("Name")`, `Region("Name")`, `World()`. Several add up |
| `.Except("a,b")`, `.Only("a,b")` | closed to these groups; open only to these groups |
| `.Answer(line)` | the plain answer, in the speaker's voice, without quotation marks (the person's speech wraps it) |
| `.Where(line)`, `.Who(line)`, `.What(line)`, `.How(line)` | answers to the question words; without one the plain answer is used |
| `.Heard(scope, line)` | the vaguer answer of those who have only heard of it: scope `"region"` (the rest of the region) or `Area("Name")`; optional, and a subject without one gets a shrug outside its reach |
| `.Asker(standing:, quest:, level:)` | what the asker must have: `quest: "id 1"` (that quest at that state or more), `level: 5`. `standing: "FACTION TIER"` is that standing or better with a faction ("Factions and standing") |
| `.Refuse(line)` | said to an asker who does not meet the needs (default: the shrug) |
| `.Quest(ids)` | as `AddTopic`'s: the answer and the question go in the asker's quest journal |
| `.Secret()` | the row is about a hidden place; the lint then keeps it to an area and checks its text |
| `.Line(id)` | a stable id for tests and `DoesNotKnow`; default: the first key |

### The person

Set in a person's `Create()`:

| Member | Meaning |
|---|---|
| `Group("child")`, `Group("thief,guard")` | the groups the person is in, any number. A group is a registered word (`/secure/tags`, `GroupList`: child, guard, merchant, thief, priest, scholar, noble, stranger, drunk), so a typo is a lint error |
| `Home(path)` | where their knowledge comes from: a room or a domain folder. Default: the area of the room they were **first placed in**; a wanderer keeps the home it started in |
| `Knows("key or id")`, `DoesNotKnow("key or id")` | override every rule of the row, either way: the child who knows, the scholar who does not |
| `Shrug(line)` | their own "I don't know", spoken |
| `Role(line)` | how others describe them, for the people rows below: `Role("the blacksmith, in the smithy on the square")` |
| `Taciturn = true` | answers only from their own topics |

`QueryKnows(subject)` returns what a person would do (`answer`, `heard`, `refuse`, or empty for a shrug), for tests.

### Question words

`ask NPC about X` is the form taught. Also understood: `ask NPC where is X` (`where's`, `where are`, `where can I find`), `who is X` (`who's`, `who are`), `what is X` (`what's`, `what are`) and `how do I X` (`how can I`, `how to`). The person is the first word or words, as far as the question word. A person's own topics are still matched on X alone, so nothing that exists changes.

### People and places for free

Two subjects need no row. **Its people**: each peaceful person whose home is in an area and who has a `Role` line can be asked about by the area's people ("Garth? The blacksmith, in the smithy on the square."). **Its places**: a room with `Directions("Past the market, through the gate and on your left.")` can be asked about by its area's people by its short description, with or without "the" ("The Gilded Pot? Past the market, ..."). Without `Role` or `Directions` nothing is made. **No place is made** for a room behind a hidden exit, for a room of an area that sets `Sealed = true`, or for anything under `/wiz`; a hand-written row about such a place must be `.Secret()`.

### Wizard command

- `lore X` (level 1): the rows of the subject X, with their reach, groups, heard lines and needs.
- `lore X who`: every person now in the world who would answer from lore, grouped by area, with which line (answer, heard, refuse), as you would be asked. The quickest check of "do the children know?". Their own topics are not shown.
- `lore NPC`: one person's home, groups, exceptions, role, and which subjects they would answer.

### Conventions

One file per area; answers in the speaker's voice; `.Heard` lines vague; nothing a hidden place would want kept (the lint checks every row's text against the world's forbidden names unless the row is `.Secret()`). `tests/lore_test.py` has a fixture table, people in four areas of two regions, and every case above; `tests/lint_area.py` check 23 reads the tables and the people:

- every group is registered; every `Area`, `Region`, `Room`, `About` and `Home` exists; every `Asker` quest is defined somewhere and every `standing` faction exists;
- no two rows share a key with the same reach; every `Knows` and `DoesNotKnow` names a key or id of a row;
- a row about a place behind a hidden exit or in a sealed area is an error unless `.Secret()`, and a secret row reaches no further than an area;
- a warning for a row that no person in its areas would answer.

## Factions and standing

A faction is a power of the world that keeps an opinion of each character: one number (its *standing*), shown to the player as a word. The ledger `/secure/factions` keeps the numbers, by character, in its own save file; a game brings the factions and the numbers as data. A world with no `/factions` directory has none, and everything below does nothing there.

| Tier | From | What the engine does with it |
|---|---|---|
| Hostile | -1,000 (the bottom) | the faction's shops refuse to trade |
| Suspicious | -500 | shop prices +25% |
| Neutral | 0 | nothing |
| Friendly | 1,000 | shop prices -5% |
| Trusted | 3,000 | -10% |
| Honored | 6,000 | -15%; the faction's first title; event `faction.honored` |
| Exalted | 10,000 | the second title; event `faction.exalted` |
| Legendary | 20,000 | the third title; event `faction.legendary` |

A character who has not met a faction is *Unknown* to it.

### A faction

One file in `/factions`, named by its id, that inherits `/std/faction` and sets its fields in `Create()`.

```csharp
// File: /factions/anvil.cs
// @inherit /std/faction
public class FactionAnvil : Faction
{
    public override void Create()
    {
        FactionId = "anvil";
        FactionName = "The Anvil Company";
        ShortName = "the Company";       // in speech: "The Company holds you at 240"
        Motto = "Struck True";
        WhereFound = "Met at the smithy.";
        StartsKnown = true;              // false: listed only once the character has met it
        Hidden = false;                  // true: named to nobody who has not met it, and left out of every keeper of ledgers' list
        SortOrder = 1;                   // its place in the list; Plural = true for "the Riders think"
        Relations = new Dictionary<string, int> { { "riders", 10 }, { "millers", -20 } };  // percent of a large gain that reaches them
        Remarks = new[] { "", "You have nerve.", "We remember.", "", "Good to see you.", "Come in, friend.", "", "", "" };  // by tier, 0 (Unknown) to 8
        TitleHonored = "Friend of the Anvil";
        TitleExalted = "Hammer of the Anvil";
        TitleLegendary = "Lord of the Anvil";
    }
}
```

`/factions/config` (a plain `MudObject`) holds the world's numbers as functions; each has a default, so give only what differs. `QueryTierMinHostile()` to `QueryTierMinLegendary()`; `QueryGoldPerPoint()` 10, `QueryDonationFullBand()` 50, `QueryDonationHalfBand()` 50, `QueryDonationCapPoints()` 2999; `QueryRepeatFullCount()` 3, `QueryRepeatHalfCount()` 3, `QueryRepeatFullPercent()` 100, `QueryRepeatHalfPercent()` 50, `QueryRepeatTailPercent()` 10, `QueryRepeatMinimum()` 1; `QuerySpilloverThreshold()` 50, `QuerySpilloverFloor()` 0; `QueryAttackPenalty()` -100, `QueryKillPenalty()` -500, `QueryAttackMemory()` 120 (seconds in which blows at the same creature are one attack); `QueryTradeSuspicious()` 25, `QueryTradeFriendly()` -5, `QueryTradeTrusted()` -10, `QueryTradeHonored()` -15; `QueryQuietBelow()` 10 (a change with no reason, or for a kill, smaller than this is not told); `QueryStartBumpFaction()` and `QueryStartBumpAmount()`, given to each character once. `QueryQuestStanding()` is below.

### Its people

Fields of any living thing, NPC or monster:

```csharp
Faction = "anvil";            // to talk to them is to learn of the faction; attacking them costs 100, killing them 500 and at least down to Suspicious
FactionOutcast = true;        // one of them that they would not miss: costs nothing
EnemyOf("anvil", 15, "bounty.wolves");   // killing this one pleases a faction; with a key, less each time it is done in a day
```

An NPC with a `Faction` says the faction's remark for the character's tier before its first words of a visit; override `FactionRemark(who, line)` to say something else, or `""` for nothing. Three more fields: `StandingContact` (asked about "standing", tells the exact number with its own faction and what the next tier needs), `StandingClerk` (tells the number with every faction the asker has met, hidden ones left out), and `TakesDonations` (`donate N gold to NAME`; `DonationThanks` and `DonationEnough` are its lines). `AddTopic(keywords, line, "anvil", "trusted")` makes a topic that only answers those in good standing. `/std/reputation_ledger` is a book to put in a room that shows its reader their number: inherit it and set `FactionId`.

### Giving and taking

```csharp
LoadObject("/secure/factions").Call("Adjust", player, "anvil", 25, "for the delivery", "job.delivery");
```

`Adjust(who, faction, amount, reason, key)`: the reason ends the line the player reads ("The Anvil Company thinks better of you for the delivery."). With a `key`, the same work counts in full three times a day, half three times, then a tenth; `""` is for what can be done only once. The day runs for 24 hours from the first time. A gain of 50 or more also reaches the factions in `Relations` that the character has met; this never pushes a standing below 0, and goes no further than one step. `AdjustOnly` is the same without that. Work in tens for a small favour, 25 to 50 for an errand, 100 to 200 for a quest, 500 for something they will tell of.

Quests are data: `QueryQuestStanding()` in the config returns quest id to `"anvil 150 only;riders 50 only|for the errand"`: each faction and amount (`only`: no share to others), then, after `|`, the reason if one is wanted. It is paid once, when the quest is first finished, and at login to a character who had finished it before the row was written.

All of these refuse sandbox code and objects outside the game's trees. Wizards neither win nor lose standing.

### Asking for it

- A thing: `RequireStanding("anvil", "trusted")` in `Create()`: nobody else can wield, wear or use it, and its description says so. What is worn stays on if the standing falls, until it is taken off.
- A shop: a shopkeeper with a `Faction` has the prices in the table above. `AddStock(path, price, "trusted")` is listed for everyone, marked with whom it is for, and sold only to them. `ShunLine` is what the Hostile hear.
- An exit: `StandingExit("north", "anvil", "friendly", "The door is for friends.")`, for an exit already in `Exits`.
- A rank or a row of lore: `standing anvil trusted` as a requirement, `Asker(standing: "anvil trusted")`.
- Anything else: `LoadObject("/secure/factions").Call<bool>("AtLeast", name, "anvil", "trusted")`; also `Points`, `Tier` (0 Unknown to 8 Legendary), `TierName`, `Knows`. `Discover(who, "anvil")` tells a character of a faction without a number.

**Hidden factions.** The player's commands answer a faction not met as one that does not exist, a requirement does not name it, and a change to another faction neither moves nor reveals it. Do not name it in a refusal, a topic or a shop's line that anyone can read.

Players use `standing` (also `reputation`, `factions`), `standing NAME`, `donate`, `titles` and `help standing`. `tests/faction_test.py` checks all of this with invented factions.

## Credits: who made it

Any room, creature, person or item can say who made it. In `Create()`:

```
SetCredits("Ada Quill, Ben Hart", source: "the old yard map", from: "the first draft, 2003", note: "redrawn for this game");
```

Only the authors are required (one name, or several separated by commas); `source` (where the work came from: a file, a book, an earlier game), `from` (the period or place it belongs to) and `note` are optional. The data lives on the object and is not saved with a character.

An object that sets nothing takes the credits of its area: the nearest `area.cs`, going up from the object's own directory, that calls `SetCredits`. If there is none, it takes the world's, which the world configuration (`/world/config`) sets the same way in its `Create()`. So a whole game is covered by one line, and a part of it by one line in its `area.cs`; nothing has to be added to every file.

Players use `credit` (also `credits`): with nothing after it, the room they stand in (its authors, source, period and note, and one line for its area); `credit THING` for a creature, person or item in the room or carried; `credit here` and `credit room` mean the room; `credits all` lists everyone credited in the area they stand in, once each, sorted, with how many files they made (it loads the area's files, up to 600, to read them, so it is a command for people, not for scripts). `help credits` explains it. The command shows an object's credits only to someone who can name it, so it says nothing of an area the player is not in. `tests/credits_test.py` runs it against the demo world.

## Areas, regions, skills and classes

**Area and region names.** Put an `area.cs` in the directory of your rooms. Every room in that directory then belongs to the area it names, and `score` shows "Area ...   Region ...". Nothing is repeated in the rooms.

```
// Path: /domains/example/area.cs
// @inherit /std/area
public class ExampleArea : Area
{
    public override void Create() { AreaName = "The Example"; RegionName = "Greenvale"; }
}
```

**A locked exit that opens with an item.** Override `QueryExitPath(string direction)` in the room (see `/domains/hollow/village/north_road.cs`, which closes the road north without the travel pass).

**A skill, spell or trait** is one file in `/skills`, found by the registry without any list to edit. It inherits `/std/skill` (a `Command` word, `EnduranceCost` or `FocusCost`, `Preparation`, `Recovery`, `Target` of `enemy`, `friend` or `item`, and `Resolve(user, target)`) or `/std/trait` (`Mods["armor"] = 1;` and the other modifier keys listed in CLASS_SYSTEM.md section 12). Items grant skills by overriding `QueryGrantedSkills()`.

**A skill's ranks** (docs/specs/skill-ranks.md; CLASS_SYSTEM.md section 13). Every skill with a command word has ranks without any work: rank r needs level 5 x (r - 1), and a rank you do not describe adds 30% of the rank I value to each effect and 15% of the rank I cost to each cost. Write a table only where you want other numbers, in the skill's own `Create()`:

```
// Path: /skills/arcane_bolt.cs (the real one, shortened)
        FocusCost = 20;                              // rank I's cost (key "focus"; "endurance" for EnduranceCost)
        Effect("min", 6);                            // rank I numbers of the skill's own, by name
        Effect("max", 9);
        RankRow(2, "min=8;max=12;focus=23");         // rank II; a key left out takes the default step
        RankRow(3, "min=10;max=14;focus=26");        // rank IV and on: the default step from rank III
```

Read every number through the helper, never with your own arithmetic: `RankInt("min", RankOf(user))` in `Resolve` (the engine already reads `focus`, `endurance`, `tohit` (ToHitBonus), `crit` (CritChance), `factor` (DamageFactor) and `hits` (Hits, the separate blows of an attack skill) at the user's rank). Override `QuerySummaryAt(rank)` so `skills` shows the rank's numbers. `FixedKeys.Add("seconds")` keeps a number (a duration, a count) the same at every rank unless a row names it; `hits` is fixed already. `RankRow(3, "hits=3;factor=0.6", "Triple Strike")` renames the skill from that rank on. `MaxRank = 1` makes a skill rank I only; `MaxRank = 2` stops it at II. `python3 tests/balance_sim.py check` compares the fighting skills' tables with the simulator's `SKILL_RANKS`, so change both.

Three more things a skill's data can say (docs/CLASS_SYSTEM.md section 14):
- **A wait between uses:** `Effect("wait", 15)` (name the number once, as Minor Heal's `HealWait`). The wait is on the creature that used the skill, not on the target, is not saved, and is started by the engine when the action begins; a use during it is refused before anything is paid, with the seconds left, and `skills` shows it. `wait` is a fixed key (a rank does not change it).
- **A bigger blow as the action that starts the fight:** `Effect("opener", 2.5)` names the damage factor (rows may name `opener=` too). It applies only when the character's own command started the fight with that very action (`UseSkill(skill, target, opening: true)` from the player's `CmdSkill`); Aimed Shot (`aim`) is the one skill that has it.
- **A preparation that a blow spoils:** set `Spoilable = true`. Being hit while the action is in its Preparation cancels it and gives nothing back (Stagger gives half back); half the Recovery is still paid. Only the creature that struck the blow can cause it (`Living.SpoilPreparation(attacker)` checks `PreviousObject()`).
- A skill may demand a bow (`WeaponCategories.Add("bow")`) and refuse in `Check` (return the text; nothing is spent and no fight begins).

**A reaction** is a skill used off the combat clock: `Reaction = true` in the skill's `Create()`.

```
// Path: /skills/jab.cs (a fixture of tests/reaction_test.py, shortened)
        Title = "Jab"; Command = "jab"; Target = "enemy";
        IsAttack = true; Reaction = true;      // a blow, with the ordinary hit roll, off the clock
        EnduranceCost = 15;                    // paid when it is used
        Effect("wait", 20);                    // its own wait: required
    public override void OnHit(ObjectRef user, ObjectRef target, int damage) => target.Call("Stagger", 2.0, user);
```

- It may be used while its user is ready or recovering. Used while the user is preparing another action it is refused ("You are in the middle of your heave.") and nothing is paid. A character who is resting gets up, as for any skill; a body whose connection has dropped cannot use one.
- It resolves at once: no Preparation, and it does not move the user's Ready Time, touch the action being prepared or replace a queued one.
- It needs a `wait` of its own (the lint, check 24, reports a reaction with none as an error; a `Preparation` on it is a warning, since it is not used).
- One lock is shared by all of a creature's reactions: after any reaction no other may be used for `Living.ReactionGap` seconds (3), so one trigger cannot fire them all. The reaction just used is held by its own wait as well.
- With `IsAttack` it makes the normal hit roll (dodge, block, critical), deals damage, calls `OnHit` or `OnMiss` and starts a fight if there is none, exactly as an attack skill on the clock does, but it does not use up the user's action. Any other reaction does its work in `Resolve`.
- A creature uses one on the same terms: from its own code, `UseSkill(LoadObject("/skills/jab"), target)` (a protected method of the creature, so no other object can call it) returns the refusal text or null. The engine gives no creature a reaction.
- `skills` shows it as `[reaction; 15 Endurance; every 20 s]`.

**A skill's own blow words.** An attack skill may say how its blow reads instead of the weapon's words (`/secure/blows`): `BlowWords.Add(...)` in `Create()`. One line serves every rung; four lines give one per rung (a blow under 10%, under 25%, under 40% and 40% or more of the target's maximum Vitality). Each line is the three views of the sentence, separated by `|`, each without its subject or its full stop: what the attacker reads after "You", what the target reads after the attacker's name, and what the room reads after it. `{target}` is the target's name (it is "you" in the target's own view) and `{their}` the attacker's possessive.

```
        BlowWords.Add("slam your shield into {target}|slams {their} shield into you|slams {their} shield into {target}");
        // "You slam your shield into a goblin."   "A warrior slams their shield into you."   "A warrior slams their shield into a goblin."
```

The sentence is built as the ladder's is, so a critical hit, a block and the verbose damage note attach to it as ever. A skill that sets nothing, or sets a number of lines other than one or four, keeps the weapon's words. The lint (check 25) reports a count other than one or four and a line without three views. `tests/reaction_test.py` has a skill with one line and a skill with four.

**Several targets.** `MaxTargets = 3;` in the skill's `Create()` makes an attack skill, a reaction or a spell reach up to that many enemies: the named target first, then other enemies in the room, those already fighting the user before those that are not, in the order they came. Each target has its own dodge, hit, critical and block rolls and its own saving throw (an `OnHit` or `OnMiss` rider runs once for each), `DamageFactor` applies to each, and a creature that was not in the fight joins it ("You attack X."). The engine never picks a target the user may not fight (`CanFight`: a Safe room, a peaceful or protected creature, another player for a player); a creature using the skill turns only on its enemies and on players. A creature in the room that melee is barred against is passed over. A skill that does its own work in `Resolve` (a spell) asks for the list:

```
        foreach (var each in user.Call<List<ObjectRef>>("TargetsForSkill", target) ?? new List<ObjectRef>())
            ...   // its own dodge roll, damage and saving throw for each
```

Only the skill being resolved, from real code in a trusted tree, gets more than the one it named (a wizard's object is handed just that one and nobody joins a fight). The lint (check 26) wants a whole number from 1 to 20. `tests/targets_test.py` has a three-target skill, reaction and spell.

**Effects that tick** (damage or healing over time). `bearer.Call<bool>("AddTickEffect", id, name, seconds, tickSeconds, amount, from)`, from a skill, an item or a daemon of the game's own trees (never a wizard's object, and the call is refused for anyone else): every `tickSeconds` the bearer loses (`amount` below 0) or regains (above 0) that much Vitality, `seconds / tickSeconds` times, the first after one tick. It returns false for an amount of 0, no interval, an effect longer than an hour or of more than 200 ticks. An optional seventh argument is the line the bearer reads at each tick (`"{name} gnaws at you for {amount}."`).

```
// Path: /skills/ember.cs (shortened)
    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        // 3 damage every 2 seconds for 12 seconds; `user` is credited with the kill
        target!.Call<bool>("AddTickEffect", "ember", "Ember", 12, 2, -3, user);
        // healing: user.Call<bool>("AddTickEffect", "mend", "Mending", 9, 3, user.Call<int>("ScaleHealing", 4), user);
    }
```

- Damage goes through the normal damage path with armour not applied (an absorbing effect such as a ward still takes its share); `from`, the one who placed it, is the killer and shares the experience as for any damage (a player earns it while in the room, alive and awake, as ever). A damage tick is skipped while the bearer stands in a Safe room, and a player's damage over time never lands on another player (the call is refused).
- One effect to an id: a new one replaces the old and restarts the clock. Different ids run side by side. **Healing over time of every kind shares one slot:** a new healing effect replaces whatever healing the bearer has, whatever its id (crafted food, `HealPerTick`, now goes through this call with the id `craft.heal`, and its lines are as they were).
- It is shown in `score` and `stat` like any timed effect, ends at the bearer's death, is not saved, and a creature that recovers after a fight loses its damage effects with its other harmful ones. `RemoveEffect(id)` ends one early.
- The healing, the damage and the lines are the skill's: scale the amount first (`ScaleHealing`, `ScaleSpellDamage`) as a spell does for a direct effect.

**One-shots** (a charge that an event uses up). `bearer.Call<bool>("AddOneShot", id, name, seconds, event, charges, options)` (and a seventh argument, the lines `"when used|when its last charge is gone|when its time runs out"`, `{name}` filled in, an empty part keeping the default), from trusted code as for a tick. Three events:

| Event | Options | The effect |
|---|---|---|
| `incoming_blow` | `block=1` or `miss=1` (exactly one) | the next blow that would land on the bearer is stopped whole (no damage, no rider, "turns the blow aside") or is made to miss (it reads as any miss) |
| `outgoing_blow` | `bonus=50`, `crit=1` (either or both) | the next blow the bearer lands deals that percent more and/or is a critical hit; a miss or a dodge does not use it up |
| `lethal` | `share=25` | damage that would kill the bearer leaves them at that percent of their maximum Vitality (at least 1) |

```
        user.Call<bool>("AddOneShot", "ward", "Ward", 6, "incoming_blow", 1, "block=1");         // blocked whole, once, for 6 seconds
        user.Call<bool>("AddOneShot", "edge", "Edge", 30, "outgoing_blow", 1, "bonus=50");       // the next blow 50% more
        user.Call<bool>("AddOneShot", "save", "Save", 60, "lethal", 1, "share=25");              // once, for a minute
```

A blow is what a hit roll decides (a weapon blow, an attack skill, a creature's attack): a tick, a burn and a spell's direct damage are not blows and never use up `incoming_blow` or `outgoing_blow`; `lethal` is used by any damage. Each use takes one charge, with a line to the bearer; when the last charge is gone, or the time runs out, the effect ends with a line (`Ward is spent.` / `Ward fades.`). One effect to an id (a new one replaces the old); not saved; ended by the bearer's death. `QueryCharges(id)` says what is left. `tests/oneshot_test.py` has one of each.

**Conditions a skill can ask for** (all data, none set by default; lint check 26 reads the numbers).

| Property | Meaning |
|---|---|
| `AfterMissSeconds = 4` | usable only within that many seconds after an enemy's blow missed the user or was dodged by them (a blow blocked whole does not count) |
| `ConsumesItem = "id"`, `NeedsItemText = "a cloth strip"` | needs a carried item with that id and uses up one of it (one of a stack) when the skill is used; refused with "X needs a cloth strip." without it |
| `FromHidingOnly = true` | usable only as the blow that opens a fight from hiding; refused in plain sight and once a fight is on. It is an opener, so the opener cap applies |
| `OpenerCapBase`, `OpenerCapPerLevel`, `OpenerCapFloor` | the existing cap on an opener against a stronger target, now data: the highest share (percent) of the target's Vitality the blow may take is `max(Floor, Base + PerLevel x (user level - target level))`; a Base of 0 means no cap |
| `Effect("low_share", 25)`, `Effect("low_factor", 2.0)` | against a target below that percent of its maximum Vitality the damage factor is `low_factor` in place of `DamageFactor` (`RankValue` ranks work as for any effect) |

```
        FromHidingOnly = true; OpenerCapBase = 60; OpenerCapPerLevel = 5; OpenerCapFloor = 20;
        Effect("low_share", 25); Effect("low_factor", 2.5);
```

An opener from hiding was already detected for a skill used while hidden; `FromHidingOnly` exposes that detection rather than adding another. The conditions are checked for a player's use; a creature's use of a skill checks only the item and the hiding rule.

**Trait hooks.** A `/std/trait` sets these in `Mods` (read through `QueryMod`, so any source that adds mods works):

| Mod | Effect |
|---|---|
| `glancing = 40` | a melee hit roll that fails (not a dodge, not a forced miss) lands as a glancing blow doing that percent of the damage: never a critical hit, no rider, no outgoing one-shot used; the block roll still applies |
| `block` | raises the block chance (existing; needs a shield or a natural block) |
| `block_stagger = 3` | an attacker whose blow was blocked by the bearer is staggered that many seconds |
| `damage_vs_TAG = 25` | percent more damage against creatures carrying the registered, active tag `TAG` (sums over its tags) |

**Forks.** A class file may offer a choice of two. `Fork("duel", 4, "first_skill", "second_skill")` in the class's `Create()`: at level 4 the character may take ONE of the two (either side may be a skill, a spell or a trait, and the two need not be of one kind). `TraitAt("trait_id", 8)` is the trait's own `SkillAt`: a trait that waits for a level.

- A fork's id is its own and unique among all class files. The sides are given by the fork alone: do not also list them in `Skills`, `Traits`, `SkillAt` or `TraitAt` (lint check 27 says so, and also checks that both sides exist in `/skills`, are two different ones, and that the level is a whole number from 1 to 100).
- Until the character chooses, neither side is had (no command, no trait modifiers, no rank to buy). The choice is saved on the character, and a side the class stops offering is read as no choice.
- The choice is offered through `/secure/picker` as a list of the two with a confirmation: a number, then the same number again. The line under the choice, "It costs..." for a trainer's ranks, is the world's for a fork: `ForkCostText` in the world config (`{name}` is the option's name; the default is a plain reminder that only one of the two can be had).
- A fork that is open is a waiting choice, so `choices` opens (or reopens) it; it is registered again at every login. It is announced once, at the level-up that opens it, in one line ("You have a choice to make: type `choices`"), and `score` and `skills` show it as waiting until it is taken.
- `skills` also lists a "Still to come" block: the nearest level above the character's at which a class gives anything (a skill, a trait or a fork, the last as "a choice between A and B").
- A trainer of ranks (`TeachCalling`) also offers the ranks of the sides of its calling's forks, but shows a side only to a character who took it.
- **Changing a fork** is trusted code's alone (a trainer or a quest, in `/domains`, `/std`, `/classes` and the like; never a wizard's own object or a player): `int bought = player.Call<int>("ChangeFork", "duel", "second_skill")`. The side given up is removed, any effect of it that is running is ended (`EndEffectsOf`: the effects whose id is the skill's id, or begins with the skill's id and a dot, such as `first_skill.ward`; name the effects of a skill that way), its bought ranks are dropped and their number (the ranks above I) is returned so that the game can refund them, and the other side is given. It returns -1 and changes nothing when the fork does not exist or nothing was chosen at it, when the new side is not the other one, or when the caller is not trusted.

```
        // /classes/scout.cs
        Fork("duel", 4, "pin_down", "slip_away");
        TraitAt("steady_hand", 8);
        // a world's trainer, refunding the ranks it sold
        var ranks = who.Call<int>("ChangeFork", "duel", "slip_away");
        if (ranks > 0) who.Call("AddGold", ranks * 40);
```

**Elements.** The `element` tag family (`fire`, `frost`, `shock`, `holy`, `shadow`, `poison`) is active: a skill or spell may name one as the kind of its damage, and a creature, weapon or armour may carry one as a tag (the lint accepts it; the `affinity` words, weak-X, resists-X and immune-X, are still reserved).

- An attack skill sets `Element = "fire";`: its blows carry it. A spell or any trusted code names it in the damage call: `target.Call("TakeDamage", 15, user, QueryElement())` or `ApplyDamage(amount, user, kind)`, and for a burn the eighth argument of `AddTickEffect` (`..., user, "", "shock")`. A word that is not an element or a physical type (`blunt`, `slashing`, `piercing`) is read as no kind.
- It changes nothing about the damage. No creature has a weakness or a resistance, and a creature tagged with an element takes the same damage as one with none. The one thing it does is to be seen: a creature's own code overrides `protected override void OnDamaged(int applied, string kind, ObjectRef? from)` (called after the Vitality were lost, with "" for no kind), and anyone may ask `QueryLastDamageKind()`. A blow with no element carries its weapon's physical type, or "" for an unarmed one.
- The lint reads `Element = "..."` of a skill and refuses a word that is not an active element tag.

**Stagger, spoiling and interrupts** (three small hooks; nothing changes unless used).
- `stagger_immune`: a mod, from a trait or from a timed effect (`who.Call("AddEffect", "steady", "Steady", 20, "stagger_immune=1", 1.0, 0)`). While it is above 0 a stagger (`Stagger`, a blocked blow's stagger, a shield blow) does not take hold: the bearer reads "You stand firm." and whoever tried is told. An interrupt (`InterruptPreparation`) is a different thing and is not stopped by it.
- `spoil_forgive`: a trait mod, a count: that many blows per preparation do not spoil a spoilable action (with 1, the first blow that lands is forgiven and the second spoils it). Default 0.
- An interrupt that bars the action already existed: `target.Call<bool>("InterruptPreparation", user, pushSeconds, barSeconds)` stops the action in its Preparation and bars that action's id for `barSeconds` (the two-argument form leaves the bar out; `BarAction` bars any id or kind).

**Flat bonus damage and forgetting.**
- On an attack skill: `BonusDamage = 4; BonusElement = "holy"; BonusTag = "undead"; BonusVsAmount = 6;`. The amount is added to the weapon's blow (so Physical Power scales it with the rest); against a target carrying `BonusTag` the amount is `BonusVsAmount` instead. `BonusElement` is the damage's kind when the skill has no `Element` of its own. Lint check 26 reads all four.
- A trait mod `damage_while_EFFECTID = 3` adds that much to every blow while an effect of that id is on the user (`AddEffect("surge", ...)`; any effect id, a tick or a one-shot too).
- `List<ObjectRef> gone = player.Call<List<ObjectRef>>("SlipAway")`, trusted code only: each enemy in the room rolls the sneak notice roll (`/secure/sneak`: the same chance, light and Sneak rank as a creature noticing a sneaker; a creature tagged `boss` always notices); one that does not forgets the character: both leave each other's fight lists, it is back among the creatures that have not noticed them (it may roll again every ten seconds), and the character reads "X loses sight of you." The return is the creatures that forgot. When none is left the character is sneaking and the fight is over for them. (A test fixes the dice with `/secure/sneak` `SetTestRolls("notice:99.9")`.)

**Stances, marks, wards with a hold and forced targets.** All from trusted code, as for a tick; `tests/fight_hooks_test.py` has one of each.

| Call or property | Meaning |
|---|---|
| `user.Call<bool>("EndEffectOnMove", id, line)` | ties a running effect to the place: it ends, with the line, when its bearer leaves the room by any way. Call it after each `AddEffect` of that id |
| `creature.Call<bool>("Provoke", who, seconds)` | the creature fights `who` first for that long, whoever else is there. False for a player's character: nobody chooses a player's target |
| `user.Call<bool>("PlaceMark", target, id, seconds, steps, "armor=-1;tohit=2;all=1;blows=1")` | a mark on one creature: `armor` for each step, `tohit` points for the one who placed it (`all=1`: for every player), ended by the holder's next blow with `blows=1`. One creature to an id: a new mark moves it. Marks of one id by two holders do not add up |
| `QueryMarked(id)`, `QueryMarkSteps(id)`, `ClearMark(id)` | what the holder has marked, how many steps, and its end |
| `bearer.Call<bool>("GrantWard", attacks, seconds, wording, skill, meleeOnly, hold, endLine)` | the ward of `GrantWard`, and: `skill` is told of each refusal (`OnWard(user, attacker, damage)`, with what the blow would have rolled), `meleeOnly` lets blows from a distance through, and `hold` ties the ward to an object in the room (it ends, with the line, when the two part) |
| `target.Call<bool>("BarAction", "prepare", seconds)` | bars every action that has a Preparation; those without one are still open |
| `player.Call<string>("SlipOut")` | `SlipAway`, and then out by a random way that is open, unseen; returns the direction, or "" |

On a skill: `NoDodge = true;` (the blow cannot be dodged; it can still miss), `OncePerFight = true;` (once in a fight, and never twice within a minute), and three things to override for an attack that depends on its target: `QueryToHitAgainst(user, target)`, `QueryDamageAgainst(user, target)` and `QueryFactorAgainst(user, target)` (0 keeps the skill's own factor).

`YieldsWord = true;` is for a skill whose command word means something else as well (`snuff` a torch, `value` a sword in a shop). When what follows the word is not a creature in the room, or when anything follows the word of a skill with no target, the word is left to its other meaning.

**Gated exits by a phrase.** The verbs of `GatedExit(direction, path, key, verbs...)` may be phrases (`"open hatch"`, `"climb down"`); "the" is ignored, and a word that is listed only in a phrase answers to that phrase alone. A class's `GateFight` is the line of its gate for somebody in a fight.

**A room's rest speed.** `room.Call<bool>("SetRestBoost", 1.5, 120)` (trusted game code: a skill, an object of `/domains`): for 120 seconds everyone who rests in that room rests 1.5 times faster again (factor above 1 and up to 5; 1 to 3600 seconds). One at a time per room: a weaker factor than the one running is refused (false), an equal one only extends it, a stronger one replaces it. The rest line ("You sit down to rest. The place is restful.") and `score` ("... times as fast (the place is restful: ...") show it. `QueryRestBoost()` and `QueryRestBoostLeft()` read it. Not saved.

**Trait mods that were gaps** (each `Mods["key"] = n;` of a trait, or an effect's mods; all default to nothing).

| Mod | Effect | Where it is read |
|---|---|---|
| `weapon_reaction_reduction` (existing) | takes that much off a weapon's reaction modifier, never below 0 | `QueryItemReaction` |
| `shop_pay_pct` | percent change to what the character pays a shopkeeper (-10 is a tenth cheaper), shown in `browse`, `value NAME`, the picker's cost text and charged by `buy` | `/std/shopkeeper` |
| `shop_sell_pct` | percent change to what a shopkeeper pays the character (20 is a fifth more), in `sell` and `value` | `/std/shopkeeper` |
| `sneak_cost` | Endurance a room costs a sneaker, added to the Sneak skill's number (-1 is one less, never below 0); in `sneak`, `score` and the move | `/std/adventurer` |
| `corpse_quality_TAG` | quality steps added (or taken off) when skinning or butchering a corpse of a creature carrying the tag (clamped to 2 steps, never above the table's top) | `/secure/crafting` |
| `healing_others_pct` | percent more for healing given to someone else: `ScaleHealingFor(amount, target)` (`ScaleHealing` is unchanged) | `/std/living`; a spell calls it |
| `duration_pct_SKILLID` | percent longer for the effects of that skill: a skill writes `Lasting(user, 20)` for each duration it places | `/std/skill`, `QueryScaledDuration` |
| `cost_less_SKILLID` | a fixed amount off that skill's Endurance and Focus cost (never below 1 for a cost above 0), in use, the check and the list | `/std/living` |
| `damage_while_EFFECTID` | see above (damage while an effect is on) | `/std/living` |
| `vitality_gain_pct` | percent change to every Vitality given back to the bearer, from any source: a heal, a potion, a tick, regeneration (-50 halves it, -100 stops it) | `/std/living`, `Heal` |
| `misdirect` | the percent chance that a single-target attack of the bearer is aimed at another creature in the room instead, a friend included (never a protected one, and never a player for a player). A stray blow starts no lasting fight between two creatures | `/std/living` |
| `sure_flee` | above 0, `flee` cannot fail | `/std/adventurer` |
| `healing_received_pct` | percent more for healing that reaches the bearer (`ScaleHealingFor`) | `/std/living` |
| `vitality_max_pct`, `endurance_max_pct`, `focus_max_pct` | percent change to that resource's maximum (-20 is a fifth less), applied after the class modifier and the growth by level (and, for Vitality, before the flat bonus of armour); rounded to a whole number, never below 1. When the maximum falls (an effect ends) the current value is cut down to it; when it rises the current value stays as it was. `score` and the prompt show the new maximum at once | `/std/adventurer` |
| `vitality_regen_pct`, `endurance_regen_pct`, `focus_regen_pct` | percent change to that resource's regeneration, after the class modifier (never below nothing). The Endurance and Focus rates follow the maximum as well, as they always did | `/std/adventurer` |

**Help for skills.** `help WORD` answers, for a skill, a spell or a trait, when WORD is its command word, its id or its title (any case) and the character has it or sees it in their own `skills` list: the skills and traits of their classes (hidden ones they hold too), what an item grants, both sides of their own forks (taken or not), and the "Still to come" block. It prints the title (and the command word), the bracketed line of `skills` (cost, time, or the reaction and its wait; none for a trait), the skill's `Summary` and its `HelpText` (left out when empty or the same as the summary). A skill of a class the character does not hold, hidden or not, is never looked at: the answer is the one for any unknown word. A built-in topic of the same word (`light`, `ranks`, `search`, a class the character holds, crafting topics, ...) wins over a skill. `help reactions` and `help choices` (also `help forks`) are built in. `tests/help_test.py`.

**A trainer of ranks** inherits `/std/trainer` (and may sell and teach recipes as well). Its players get `ranks` (also `lessons` and `lesson`; `train` with nothing after it shows the same list) and `train SKILL`, and `ask TRAINER about spells` (or spell, skills, skill, lessons, lesson) is answered like `ask TRAINER about ranks`, by the trainer's own topic whose keys include `ranks`, `train` or `training` (in that order of preference), so give each trainer one; every check and the change to the character are the rank daemon's (`/secure/ranks`), and the trainer must live in a trusted tree (`/domains`, not `/wiz`).

```
// Path: /domains/hollow/npc/halbert_quill.cs (the rank lines)
        TeachCalling("mage", 2, 2);                                  // rank II of every ranked Mage skill, on level and the default price
        AddRankOffer("arcane_bolt", 2, 40, "kills goblin 10");       // this offer on its own terms: price and requirement lines
        AddRankLine("kills goblin 10", "Ten goblins, and then we will talk about the second working.");
        ElsewhereLine = "The third rank and beyond are taught in Oakenfell, at the Hall of Legends.";
```

Requirement lines, all of which must hold (the level line is added from the cap rule): `quest QUEST-ID` (completed), `kills KIND N` (creatures of a kind slain: the beast-table kind, `Skin` or `Blood`, else `ChronicleKind`, else the file name), `kills_with SKILL-ID N` (killing blows struck with that skill), `renown N`, `standing FACTION N` or `standing FACTION TIER` ("Factions and standing"; never met for a faction the world does not have), `item /path/of/item` (shown) or `item /path/of/item take` (handed over). Default prices are `RankDaemon.RankPrices` (II 40, III 150, IV 400, V 900); a price of -1 in `AddRankOffer` uses them. Several trainers may share a room: each answers only the callings it teaches.

**A class** is one file in `/classes` inheriting `/std/pclass`: tier, parent, `Require("level", "5")`, `ExpModifier`, `AttackRate`, `Skills`, `Traits`, `Weapons`, `ArmorTypes`, `Enabled`. Advanced classes are given with `player.Call<string>("ApplyClass", id)`. CLASS_SYSTEM.md section 12 has the full story.

## Vitality, Endurance and Focus in content

The three resources are called Vitality, Endurance and Focus (they were HP, Stamina and Mana), in every message and in the code. Write new content with the new names:

| Use | Old name (still works, obsolete) |
|---|---|
| `MaxVitality`, `QueryVitality()`, `QueryMaxVitality()` | `MaxHp`, `Hp`, `QueryHp()`, `QueryMaxHp()` |
| `MaxEndurance`, `EnduranceRegen`, `QueryEndurance()`, `QueryMaxEndurance()` | `MaxStamina`, `StaminaRegen`, `QueryStamina()`, `QueryMaxStamina()` |
| `MaxFocus`, `FocusRegen`, `QueryFocus()`, `QueryMaxFocus()` | `MaxMana`, `ManaRegen`, `QueryMana()`, `QueryMaxMana()` |
| skill `EnduranceCost`, `FocusCost` | `StaminaCost`, `ManaCost` |
| armour `MaxVitalityBonus` | `MaxHpBonus` |
| crafted item `RestoreVitality`, `RestoreEndurance` | `RestoreStamina` |

The old names are thin forwarding aliases kept so that content written before the rename still loads; they will go when nothing uses them. In `prompt`, the tokens are `{vitality} {maxvitality} {endurance} {maxendurance} {focus} {maxfocus}`; the old tokens `{hp} {maxhp} {stamina} {maxstamina} {mana} {maxmana}` still expand. The keys `hp`, `stamina` and `mana` in a character's save file are unchanged.

## Corpses, in one paragraph

(Crafting adds: a corpse remembers the creature's kind, level, skin, blood and meat; each can be taken once, by `skin`, `bleed` and `butcher`, under the same 30-minute lock, and a corpse with a part still to take does not crumble when it is empty. See CRAFTING.md.)

You do not build corpses; `Monster` and the player's death make them. For a builder it means: loot and gold are in the corpse (`loot`, `get X from corpse`, `look in corpse`), nothing falls to the floor, the players who hurt the creature have half an hour to themselves, a corpse is gone at once when its last item is taken (one that was empty from the start, after two minutes), and a creature's corpse rots after ten minutes whatever it still holds (a skin included; give the creature a public `int CorpseSeconds` to change that, up to an hour), while a player's keeps its hour. Items you want a monster to always drop: `AddLoot(path, 100)`. Items lying on the floor of a room are done with `AddSpawn`.

## Testing in the game

Log in as a wizard. In your own home every command below works from level 1; on the real game's files `update` needs level 10, and `restore` level 5.

```
update ~/rooms/hall               compile (or recompile) a room and put you back in it
goto ~/rooms/hall                 walk into a room by path (or goto <player>); a room of yours is your workshop
clone /domains/example/sword      put a new object in your inventory (in the workshop: a workshop copy)
stat here                         the room: safe flag, spawns and how many are alive, exits, hidden exits, danger band
stat rat                          a creature or item in the room: level, Vitality, damage, loot
stat me                           your own numbers
restore                           restore your Vitality, Endurance and Focus (level 5); restore <creature> too
slay rat                          kill something at once with normal death (level 10)
```

A good loop: edit the file with `edit`, `update` it, `goto` the room, then try it as a player would (`ansi off` shows the plain text, `cat` shows your tags as you wrote them): `look`, `look at` every detail, `read`, `talk`, `ask ... about`, `browse`/`buy`, `kill`, `loot`. Compile errors and sandbox complaints are shown when the file loads. `update` of a room rebuilds its non-player occupants; to refresh a creature, `update` its file and then `update` the room that spawns it. Rooms re-spawn creatures at their reset time; set `ResetSeconds = 10` while testing.
