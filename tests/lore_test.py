#!/usr/bin/env python3
"""What people know: /std/lore_data, /secure/lore, the answer order of /std/npc, the question words of `ask`, groups, the wizard command
`lore`, `Directions` and `Role`, and lint check 23 (docs/BUILDING.md, "What people know").

Starts the driver on a temporary copy of the mudlib (the demo Town as the world) with fixtures of its own under /domains/loretest (four areas in
two regions, one of them sealed; people of every kind; a probe for the level 10 wizard) and, later, a table under /lore. The suite first proves
that a game with no table and no Role or Directions changes for nobody, then lays the table in while the driver runs.
Checks: the order (own topic, taciturn, lore, shrug, own shrug); reach (room, area, region, world; home by first room, by Home folder and by Home
room; a wanderer keeps its home; the most specific row wins); groups (Except, Only, both, two groups on one person, a Knows past an Except, a
DoesNotKnow against an area row); heard lines; the asker (quest state, level, Refuse); the question words; people and places made for free and the
rooms that are left out (a hidden exit, a sealed area); the journal; the wizard command; and the lint on a good and a bad mudlib.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4861 python3 tests/lore_test.py
"""
import io
import os
import re
import shutil
import sys
import tempfile
import time
from contextlib import redirect_stdout

os.environ.setdefault("LESMUDOS_TEST_PORT", "4861")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import lint_area  # noqa: E402

check = h.check
D = "/domains/loretest/"
SHRUG = 'shrugs. "I can\'t tell you anything about that."'


def area(cls, name, region, sealed=False):
    return f"""// @inherit /std/area
public class {cls} : Area
{{
    public override void Create()
    {{
        AreaName = "{name}";
        RegionName = "{region}";
{"        Sealed = true;" + chr(10) if sealed else ""}    }}
}}
"""


def npc(cls, name, body="", peaceful=True):
    first = name.split()[0].lower()
    return f"""// @inherit /std/npc
public class {cls} : Npc
{{
    public override void Create()
    {{
        Name = "{name}";
        Ids.Add("{first}");
        ShortDesc = "{name}";
        LongDesc = "A person made for the lore test.";
        Peaceful = {str(peaceful).lower()};
{body}    }}
}}
"""


def room(cls, short, exits, body="", spawn=()):
    clones = "".join(f'        MoveObject(CloneObject("{D}{x}"), Self);\n' for x in spawn)
    return t.room(cls, short, exits, body=body + clones, reset=3000)


AREAS = {
    "hub/area": area("LoreHubArea", "Hubtown", "Vale"),
    "farm/area": area("LoreFarmArea", "Farmstead", "Vale"),
    "far/area": area("LoreFarArea", "Faraway", "Coast"),
    "vault/area": area("LoreVaultArea", "Vault", "Vale", sealed=True),
}

ROOMS = {
    # Hubtown: the square, the inn, the cellar under the square (a hidden way down)
    "hub/square": room("LoreSquare", "The Market Square", {"east": D + "hub/inn", "south": D + "farm/barn"},
                       body='        HideExit("down", "' + D + 'hub/cellar", "", 10);\n', spawn=("garth", "pip", "tilly", "shrugger", "mute", "sage", "brute")),
    "hub/inn": room("LoreInn", "The Gilded Pot", {"west": D + "hub/square"}, spawn=("merl",)),
    "hub/cellar": room("LoreCellar", "A Dusty Cellar", {"up": D + "hub/square"}, body='        Directions("Down the secret stair under the square.");\n'),
    # Farmstead
    "farm/barn": room("LoreBarn", "The Old Barn", {"north": D + "hub/square", "south": D + "far/dock"},
                      body='        Directions("Past the orchard, on the left.");\n', spawn=("hob", "wren", "fen")),
    # Faraway (another region): the dock, where a lodger from the inn and a drifter from the hub also stand
    "far/dock": room("LoreDock", "The Salt Dock", {"north": D + "farm/barn"},
                     body='        Directions("Follow the shore road to its end.");\n', spawn=("sal", "lodger", "drifter")),
    # a sealed area: its room has Directions, and nobody is told of it
    "vault/hall": room("LoreVaultHall", "The Vault Hall", {"out": D + "far/dock"}, body='        Directions("Behind the sealed door.");\n'),
}

NPCS = {
    "garth": npc("LoreGarth", "Garth", '        Group("guard");\n        Role("the gate guard, at the north gate");\n'
                 '        DefineQuest("lore-test", "A Test", "Hubtown", "done", "gave up");\n'),
    "pip": npc("LorePip", "Pip", '        Group("child");\n        Knows("brass door");\n'),
    "tilly": npc("LoreTilly", "Tilly", '        Group("child");\n'),
    "shrugger": npc("LoreShrugger", "Shrugger", '        Shrug("Dunno, mister.");\n'),
    "mute": npc("LoreMute", "Mute", '        Taciturn = true;\n        AddTopic("hello", "A single line.");\n'),
    "sage": npc("LoreSage", "Sage", '        Group("scholar");\n        DoesNotKnow("speakeasy");\n'),
    "brute": npc("LoreBrute", "Brute", '        Role("the brute, behind the bar");\n', peaceful=False),
    "merl": npc("LoreMerl", "Merl", '        Group("merchant");\n        Role("the innkeeper, at the Gilded Pot");\n'
                '        AddTopic("gilded pot", "I run it, and that is all I say.");\n'),
    "hob": npc("LoreHob", "Hob", '        Role("the farmer, at the old barn");\n'),
    "wren": npc("LoreWren", "Wren", '        Group("child");\n'),
    "fen": npc("LoreFen", "Fen", '        Group("thief, child");\n'),
    "sal": npc("LoreSal", "Sal", '        Role("the ferryman, on the salt dock");\n'),
    "lodger": npc("LoreLodger", "Lodger", '        Home("' + D + 'hub/inn");\n'),
    "drifter": npc("LoreDrifter", "Drifter", '        Home("' + D + 'hub");\n'),
}

# The table, laid in while the driver runs.
TABLE = r"""// @inherit /std/lore_data
/// <summary>What the people of the test areas know.</summary>
public class LoretestTable : LoreData
{
    public override void Create()
    {
        // The people of Hubtown know the inn; the rest of its region has heard of it; the far coast has heard of it too, vaguely.
        Subject("gilded pot,the pot,pot")
            .About("/domains/loretest/hub/inn")
            .Answer("The Gilded Pot? Best stew for a mile.")
            .Where("North of the square, under the lamp.")
            .Heard("region", "In Hubtown, I think. Never been.")
            .Heard(Area("Faraway"), "Some inn up the coast, I hear.");

        // Closed to children, open to the rest of Hubtown.
        Subject("brass door,speakeasy")
            .Known(Area("Hubtown"))
            .Except("child")
            .Answer("Down the alley, behind the tannery.");

        // Only thieves and guards; and the asker must have started the quest.
        Subject("fence,stolen goods")
            .Known(Area("Hubtown"), Area("Farmstead"))
            .Only("thief,guard")
            .Answer("There is a man under the bridge who does not ask where things came from.")
            .Asker(quest: "lore-test 1")
            .Refuse("Never heard of any such thing.");

        // The same key at two reaches: the area row beats the world's for Hubtown.
        Subject("market").About("/domains/loretest/hub/square").Answer("The market is on the square.");
        Subject("market").Known(World()).Answer("A market is where things are sold.");

        // A room row beats an area row for those whose home is that room.
        Subject("well").Known(Area("Hubtown")).Answer("The well is somewhere in town.");
        Subject("well").Known(Room("/domains/loretest/hub/square")).Answer("The well is right here on the square.");

        Subject("hearth").Known(Room("/domains/loretest/hub/inn")).Answer("The hearth is the inn's.");

        // Everyone in the region knows the town.
        Subject("hubtown,the town").Known(Region("Vale")).Answer("Hubtown is the town on the river.");

        // Everyone knows this; with a level needed for the other.
        Subject("sun,the sun").Known(World()).Answer("It rises in the east.");
        Subject("treasure map").Known(World()).Asker(level: 5).Answer("X marks the spot.");

        // Question words: a line for each, and one that falls back to the answer.
        Subject("river")
            .Known(World())
            .Answer("The river runs south.")
            .Where("South of town.")
            .Who("The river is nobody.")
            .What("Water, mostly.")
            .How("You wade it.");
        Subject("ford").Known(World()).Answer("The ford is shallow.");

        // Goes in the asker's journal.
        Subject("old coin").Known(World()).Answer("A coin from before the town.").Quest("lore-coin");

        // A row about a place behind a hidden exit is marked secret and kept to the area.
        Subject("secret stair,cellar stair")
            .About("/domains/loretest/hub/cellar")
            .Secret()
            .Answer("Under the square, if you know where to push.");
    }
}
"""

PROBE = r"""// @inherit /std/thing
public class LoretestProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { foreach (var v in new[] { "lmove", "lquest", "lknows", "lhome", "lrows" }) AddAction(v, Do); }
    private ObjectRef? Find(string room, string name) => AllInventory(LoadObject(room)).FirstOrDefault(o => o.IsAlive && o.Call<bool>("Id", name));
    private bool Do(string args)
    {
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (QueryVerb())
        {
            // lmove ROOM NAME DEST: walk a person to another room
            case "lmove": MoveObject(Find(w[0], w[1])!, LoadObject(w[2])); Write("MOVED\n"); return true;
            // lquest ID STATE: the wizard's own quest state
            case "lquest": ThisPlayer()!.Call("SetQuest", w[0], int.Parse(w[1])); Write("QUEST " + ThisPlayer()!.Call<int>("QueryQuest", w[0]) + "\n"); return true;
            // lknows ROOM NAME SUBJECT: QueryKnows of a person
            case "lknows": Write("KNOWS [" + Find(w[0], w[1])!.Call<string>("QueryKnows", string.Join(" ", w.Skip(2))) + "]\n"); return true;
            // lhome ROOM NAME: QueryHome of a person
            case "lhome": Write("HOME " + string.Join("|", Find(w[0], w[1])!.Call<List<string>>("QueryHome")) + "\n"); return true;
            case "lrows": Write("ROWS " + LoadObject("/secure/lore").Call<int>("QueryRowCount") + "\n"); return true;
        }
        return false;
    }
}
"""

PROBE_ROOM = r"""// @inherit /std/room
public class LoretestStart : Room
{
    public override void Create()
    {
        ShortDesc = "The Test Start";
        LongDesc = "A room made for the lore test.";
        Exits["out"] = "/domains/town/square";
        ResetSeconds = 3000;
    }
    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        if ((who.Call<string>("QueryName") ?? "").ToLowerInvariant() == "chief" && Present("probe", who) == null) MoveObject(CloneObject("/domains/loretest/probe"), who);
    }
}
"""


def lay(mudlib, with_table):
    for path, src in {**AREAS, **ROOMS, **NPCS}.items():
        os.makedirs(os.path.dirname(os.path.join(mudlib, "domains", "loretest", path)), exist_ok=True)
        h.write(mudlib, D + path, src)
    h.write(mudlib, D + "probe", PROBE)
    h.write(mudlib, D + "start", PROBE_ROOM)
    if with_table:
        os.makedirs(os.path.join(mudlib, "lore"), exist_ok=True)
        h.write(mudlib, "/lore/loretest", TABLE)


def run_lint(mudlib, flt="", extra=()):
    out = io.StringIO()
    with redirect_stdout(out):
        status = lint_area.run(mudlib, flt, extra)
    return status, out.getvalue()


BAD_TABLE = r"""// @inherit /std/lore_data
public class LoretestBad : LoreData
{
    public override void Create()
    {
        Subject("one").Known(Area("Hubtown")).Answer("a");
        Subject("one").Known(Area("Hubtown")).Answer("b");
        Subject("typo").Known(Area("Nowhere")).Except("kid").Answer("c");
        Subject("far").Known(Region("Atlantis")).Answer("d");
        Subject("lost").About("/domains/loretest/hub/missing").Answer("e");
        Subject("stair").About("/domains/loretest/hub/cellar").Answer("f");
        Subject("hall").About("/domains/loretest/vault/hall").Answer("g");
        Subject("wide").Known(World()).Secret().Answer("h");
        Subject("quest").Known(Area("Hubtown")).Answer("i").Asker(quest: "no-such-quest 1");
        Subject("faction").Known(Area("Hubtown")).Answer("j").Asker(standing: "nobody friendly");
        Subject("nobody").Known(Area("Vault")).Answer("k");
        Subject("bad").Answer("l");
    }
}
"""

BAD_NPC = npc("LoreBadNpc", "Bad", '        Group("kid");\n        Knows("never heard of");\n        Home("/domains/loretest/nowhere");\n')


def lint_checks(work):
    root = os.path.join(work, "lintlib")
    h.copy_mudlib(root)
    lay(root, True)
    status, out = run_lint(root, "loretest")
    check("lint: the fixtures and their table are clean", out, "0 error(s)", absent=("ERROR",))
    check("lint: its status is 0", str(status), "0")
    status, full = run_lint(root)
    check("lint: no other file is touched by check 23 on the whole mudlib", full, "0 error(s)", absent=("ERROR",))
    os.makedirs(os.path.join(root, "lore"), exist_ok=True)
    h.write(root, "/lore/bad", BAD_TABLE)
    h.write(root, D + "hub/bad_npc", BAD_NPC)
    status, out = run_lint(root)
    check("lint: a bad table fails", str(status), "1")
    for label, text in (
        ("an ambiguity (one key, one reach)", "share the key 'one' and the same reach"),
        ("an area that is not there", 'Area("Nowhere") names no area'),
        ("a group that is not registered", "group 'kid' is not registered"),
        ("a region that is not there", 'Region("Atlantis") names no region'),
        ("an About that is not there", "About /domains/loretest/hub/missing does not exist"),
        ("a place behind a hidden exit", "behind a hidden exit"),
        ("a place in a sealed area", "in a sealed area"),
        ("a secret row that reaches the world", "a secret row may reach no further than an area"),
        ("a quest nobody defines", "quest 'no-such-quest' is not defined"),
        ("a faction that is not there", "faction 'nobody'"),
        ("a row with nobody in its area", "no person lives in its area(s)"),
        ("a row that nobody would know", "no Known and no About"),
        ("a person's unregistered group", 'Group("kid")'),
        ("a Knows that names no row", 'Knows("never heard of")'),
        ("a Home that is not there", 'Home("/domains/loretest/nowhere")'),
    ):
        check("lint: " + label, out, text)
    # The forbidden names apply to a row's text unless it is secret.
    old = lint_area.FORBIDDEN_NAMES
    lint_area.FORBIDDEN_NAMES = ("tannery",)
    try:
        status, out = run_lint(root, "lore/loretest")
    finally:
        lint_area.FORBIDDEN_NAMES = old
    check("lint: a forbidden name in a row's text is an error", out, 'forbidden name "tannery"')
    shutil.rmtree(root, ignore_errors=True)


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-lore-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    lay(mudlib, False)
    lint_checks(work)
    proc, log = t.start_driver(work, mudlib)
    try:
        chief = h.Client("chief")
        chief.read_until("> ")
        check("setup: chief becomes level 10", chief.command("promote " + h.SECRET), "level 10 wizard")
        chief.command("goto " + D + "start")
        check("setup: chief has the probe", chief.command("i"), "probe")
        for r in ("hub/inn", "far/dock", "farm/barn", "hub/cellar", "vault/hall", "hub/square"):
            chief.command("goto " + D + r)
        amy = h.Client("amy")
        amy.read_until("> ")
        chief.command("goto " + D + "hub/square")

        def ask(who, npc_, what, via="about"):
            return who.command(f"ask {npc_} {via} {what}" if via == "about" else f"ask {npc_} {what}")

        def at(room, who=chief):
            who.command("goto " + D + room)

        # ================================================================ no table, nothing generated for it: nothing changes
        # (The rooms with Directions and the people with Role exist; they make rows for people of their own area only.)
        check("none: no table rows", chief.command("lrows"), "ROWS 0")
        check("none: a topic nobody has is the old shrug", ask(chief, "tilly", "the sun"), 'Tilly ' + SHRUG)
        check("none: the old shrug for a person with a Shrug is their own line", ask(chief, "shrugger", "the sun"), 'Shrugger says: "Dunno, mister."')
        check("none: the old shrug in every form", chief.command("ask garth where is the sun"), "Garth " + SHRUG)
        check("none: a plain mortal may not run the wizard command", amy.command("lore sun"), absent=("Subject", "No subject"))
        check("none: the wizard command finds no subject", chief.command("lore sun"), "No subject matches 'sun'")
        check("none: a person's own topic is as it was", chief.command("ask mute about hello"), 'Mute says: "A single line."')

        # ================================================================ the table is laid in while the driver runs
        os.makedirs(os.path.join(mudlib, "lore"), exist_ok=True)
        h.write(mudlib, "/lore/loretest", TABLE)
        for _ in range(30):
            time.sleep(1)
            if "ROWS 0" not in chief.command("lrows"):
                break
        check("table: the daemon found the file within a few seconds", chief.command("lrows"), "ROWS 1")

        # ================================================================ the answer order
        at("hub/inn")
        check("order: an own topic beats the lore row", ask(chief, "merl", "gilded pot"), "I run it, and that is all I say.", absent=("Best stew",))
        check("order: an own topic matched on X under a question word", chief.command("ask merl where is gilded pot"), "I run it, and that is all I say.")
        at("hub/square")
        check("order: the lore answers where there is no own topic", ask(chief, "garth", "gilded pot"), 'Garth says: "The Gilded Pot? Best stew for a mile."')
        check("order: a taciturn person never answers from lore", ask(chief, "mute", "sun"), "Mute " + SHRUG)
        check("order: ...but gives its own topic", ask(chief, "mute", "hello"), "A single line.")
        check("order: an unknown subject is the default shrug", ask(chief, "tilly", "frobnicate"), "Tilly " + SHRUG)
        check("order: an own shrug is said as speech", ask(chief, "shrugger", "frobnicate"), 'Shrugger says: "Dunno, mister."')
        check("order: the best key match: the longest key found in the words", ask(chief, "garth", "the sun is up"), "It rises in the east.")

        # ================================================================ reach
        check("reach: world: everyone knows the sun", ask(chief, "garth", "sun"), "It rises in the east.")
        check("reach: area: a Hubtown guard knows the brass door", ask(chief, "garth", "brass door"), "Down the alley, behind the tannery.")
        check("reach: area: a Hubtown merchant knows it too", chief.command("lknows " + D + "hub/inn merl brass door"), "KNOWS [answer]")
        at("farm/barn")
        check("reach: area: a Farmstead person does not", ask(chief, "hob", "brass door"), "Hob " + SHRUG)
        check("reach: region: a Farmstead person knows Hubtown (the Vale)", ask(chief, "hob", "hubtown"), "Hubtown is the town on the river.")
        at("far/dock")
        check("reach: region: a person of another region does not", ask(chief, "sal", "hubtown"), "Sal " + SHRUG)
        check("reach: world: the far coast knows the sun", ask(chief, "sal", "sun"), "It rises in the east.")
        check("reach: the world's row for a person outside the area", ask(chief, "sal", "market"), "A market is where things are sold.")
        at("hub/square")
        check("reach: the most specific row wins (area over world)", ask(chief, "garth", "market"), "The market is on the square.")
        check("reach: the most specific row wins (room over area)", ask(chief, "garth", "well"), "The well is right here on the square.")
        check("reach: another room of the area gets the area row", chief.command("lknows " + D + "hub/inn merl well"), "KNOWS [answer]")
        at("hub/inn")
        check("reach: ...whose line is the area's", ask(chief, "merl", "well"), "The well is somewhere in town.")
        check("reach: a room row is for that room only (Garth's home is the square)", chief.command("lknows " + D + "hub/square garth hearth"), "KNOWS []")
        check("reach: home by first room: Garth", chief.command("lhome " + D + "hub/square garth"), "HOME " + D + "hub/square|Hubtown|Vale")
        check("reach: Home(folder): the drifter at the dock has the hub's area", chief.command("lhome " + D + "far/dock drifter"), "HOME |Hubtown|Vale")
        check("reach: Home(folder): and answers for Hubtown while standing in Faraway", chief.command("lknows " + D + "far/dock drifter brass door"), "KNOWS [answer]")
        check("reach: Home(room): the lodger at the dock has the inn for a home", chief.command("lhome " + D + "far/dock lodger"), "HOME " + D + "hub/inn|Hubtown|Vale")
        check("reach: Home(room): a room row of the inn is the lodger's", chief.command("lknows " + D + "far/dock lodger hearth"), "KNOWS [answer]")
        check("reach: ...and the drifter's, whose home is only the area, is not", chief.command("lknows " + D + "far/dock drifter hearth"), "KNOWS []")
        check("reach: a person at the dock without a Home has the dock's home", chief.command("lhome " + D + "far/dock sal"), "HOME " + D + "far/dock|Faraway|Coast")
        # a wanderer keeps the home it started in
        check("reach: a wanderer walks", chief.command(f"lmove {D}hub/square tilly {D}farm/barn"), "MOVED")
        check("reach: ...and keeps its home", chief.command("lhome " + D + "farm/barn tilly"), "HOME " + D + "hub/square|Hubtown|Vale")
        check("reach: ...and so what it knows", chief.command("lknows " + D + "farm/barn tilly well"), "KNOWS [answer]")
        chief.command(f"lmove {D}farm/barn tilly {D}hub/square")

        # ================================================================ groups
        at("hub/square")
        check("groups: Except: a child of Hubtown does not know the brass door", ask(chief, "tilly", "brass door"), "Tilly " + SHRUG)
        check("groups: Except, with a Knows: the child who does", ask(chief, "pip", "brass door"), "Down the alley, behind the tannery.")
        check("groups: the child who knows still has the other rows", ask(chief, "pip", "sun"), "It rises in the east.")
        check("groups: DoesNotKnow against an area row", ask(chief, "sage", "speakeasy"), "Sage " + SHRUG)
        check("groups: ...by the other key of the row", ask(chief, "sage", "brass door"), "Sage " + SHRUG)
        check("groups: an unrelated group is no matter", chief.command("lknows " + D + "hub/square sage sun"), "KNOWS [answer]")
        # Only: a guard and a thief (the quest first)
        check("groups: Only (and an asker's quest): a guard is refused without the quest", ask(chief, "garth", "fence"), "Never heard of any such thing.")
        check("groups: the verdict of a refused asker", chief.command("lknows " + D + "hub/square garth fence"), "KNOWS [refuse]")
        check("groups: a quest state is set", chief.command("lquest lore-test 1"), "QUEST 1")
        check("groups: Only: a guard with the quest knows the fence", ask(chief, "garth", "fence"), "There is a man under the bridge")
        check("groups: Only: a Hubtown person who is no guard or thief does not", ask(chief, "tilly", "fence"), "Tilly " + SHRUG)
        at("farm/barn")
        check("groups: Only: a farmer who is neither does not", ask(chief, "hob", "fence"), "Hob " + SHRUG)
        check("groups: two groups on one person: a thief and a child knows the fence", ask(chief, "fen", "fence"), "There is a man under the bridge")
        check("groups: ...and the fence is not the brass door (Hubtown only)", ask(chief, "fen", "brass door"), "Fen " + SHRUG)
        check("groups: a child of Farmstead, no group for the fence", ask(chief, "wren", "fence"), "Wren " + SHRUG)

        # ================================================================ heard
        at("farm/barn")
        check("heard: the region outside the area has the vague line", ask(chief, "hob", "gilded pot"), "In Hubtown, I think. Never been.")
        at("far/dock")
        check("heard: a named area has its own vague line", ask(chief, "sal", "gilded pot"), "Some inn up the coast, I hear.")
        check("heard: the verdict is heard", chief.command("lknows " + D + "far/dock sal gilded pot"), "KNOWS [heard]")
        check("heard: a subject with no heard line is a shrug", ask(chief, "sal", "brass door"), "Sal " + SHRUG)
        at("farm/barn")
        check("heard: a child with no group rule against the row hears it too", ask(chief, "wren", "gilded pot"), "In Hubtown, I think.")

        # ================================================================ the asker
        at("hub/square")
        check("asker: level: below the level the subject is a shrug", ask(chief, "garth", "treasure map"), "Garth " + SHRUG)
        chief.command("setlevel 6")
        check("asker: level: at the level it is answered", ask(chief, "garth", "treasure map"), "X marks the spot.")
        chief.command("setlevel 1")

        # ================================================================ question words
        check("words: about, the plain answer", ask(chief, "garth", "river"), "The river runs south.")
        check("words: where is", chief.command("ask garth where is the river"), "South of town.")
        check("words: where's", chief.command("ask garth where's the river"), "South of town.")
        check("words: where are", chief.command("ask garth where are the river"), "South of town.")
        check("words: where can I find", chief.command("ask garth where can I find the river"), "South of town.")
        check("words: who is", chief.command("ask garth who is the river"), "The river is nobody.")
        check("words: who's", chief.command("ask garth who's the river"), "The river is nobody.")
        check("words: what is", chief.command("ask garth what is the river?"), "Water, mostly.")
        check("words: what's and what are", chief.command("ask garth what's the river"), "Water, mostly.")
        check("words: how do I", chief.command("ask garth how do I river"), "You wade it.")
        check("words: how can I", chief.command("ask garth how can I river"), "You wade it.")
        check("words: how to", chief.command("ask garth how to river"), "You wade it.")
        check("words: no line for the word falls back to the answer", chief.command("ask garth where is the ford"), "The ford is shallow.")
        check("words: no line for who either", chief.command("ask garth who is the ford"), "The ford is shallow.")
        check("words: a person with a long name before the word", chief.command("ask sage where is the river"), "South of town.")
        check("words: an unknown person", chief.command("ask nobody where is the river"), "Usage:")
        check("words: no subject after the word is the usage line", chief.command("ask garth where is"), "Usage:")
        check("words: about still works with a question word inside it", ask(chief, "garth", "where is the river"), "The river runs south.")
        check("words: the usage line is kept", chief.command("ask garth"), "Usage: ask NPC about TOPIC")

        # ================================================================ people and places made for free
        at("hub/square")
        check("free: a person: the role line", ask(chief, "tilly", "garth"), "Garth? The gate guard, at the north gate.")
        check("free: a person by the first word of a longer name", chief.command("ask tilly who is garth"), "Garth? The gate guard, at the north gate.")
        check("free: a person of another area is not known", ask(chief, "tilly", "hob"), "Tilly " + SHRUG)
        check("free: a person who is not peaceful makes no row", ask(chief, "tilly", "brute"), "Tilly " + SHRUG)
        check("free: a person with no role makes no row", ask(chief, "garth", "pip"), "Garth " + SHRUG)
        check("free: the innkeeper's role", ask(chief, "garth", "merl"), "Merl? The innkeeper, at the Gilded Pot.")
        at("farm/barn")
        check("free: a place: its directions", ask(chief, "hob", "the old barn"), "The Old Barn? Past the orchard, on the left.")
        check("free: a place by the name without 'the'", ask(chief, "hob", "old barn"), "The Old Barn? Past the orchard, on the left.")
        check("free: a place: where is", chief.command("ask hob where is the old barn"), "Past the orchard, on the left.")
        at("hub/square")
        check("free: a place of another area is a shrug", ask(chief, "garth", "the old barn"), "Garth " + SHRUG)
        check("free: a room with no Directions makes none", ask(chief, "garth", "the test start"), "Garth " + SHRUG)
        at("far/dock")
        check("free: a place of the dock", ask(chief, "sal", "the salt dock"), "The Salt Dock? Follow the shore road to its end.")
        # left out
        at("hub/square")
        check("leaks: a room behind a hidden exit is not made a place", ask(chief, "garth", "dusty cellar"), "Garth " + SHRUG)
        check("leaks: not even for the people of its own area", chief.command("lknows " + D + "hub/square tilly the cellar"), "KNOWS []")
        check("leaks: a room of a sealed area is not made a place", ask(chief, "garth", "vault hall"), "Garth " + SHRUG)
        check("leaks: the sealed room's people (none) and place: nobody anywhere", chief.command("lore vault hall who"), "No subject matches")
        check("leaks: a hand-written secret row is still answered in its area", ask(chief, "garth", "secret stair"), "Under the square, if you know where to push.")
        at("far/dock")
        check("leaks: ...and not outside it", ask(chief, "sal", "secret stair"), "Sal " + SHRUG)
        check("leaks: a person that can be asked of leaks no hidden place", chief.command("lore dusty cellar"), "No subject matches")

        # ================================================================ the journal
        at("hub/square")
        check("journal: the answer", ask(chief, "garth", "old coin"), "A coin from before the town.")
        check("journal: the quest is offered, not yet in the list", chief.command("quests"), absent=("lore-coin",))
        chief.command("lquest lore-coin 1")
        journal = chief.command("quest lore-coin")
        check("journal: a quest row writes the asker's journal (the question and the answer)", journal, "ask Garth about old coin", "A coin from before the town.")

        # ================================================================ the wizard command
        check("lore: a subject lists its rows, reach, groups and heard lines", chief.command("lore brass door"), "closed to: child", "reach: area Hubtown", "Down the alley")
        check("lore: a subject with heard lines", chief.command("lore gilded pot"), "heard by the rest of the region", "heard by area Faraway")
        check("lore: asker needs", chief.command("lore fence"), "open only to: thief, guard", "quest lore-test 1", "refused with: Never heard of any such thing.")
        check("lore: a secret row says so", chief.command("lore secret stair"), "secret")
        out = chief.command("lore brass door who")
        for name in ("Garth", "Pip", "Merl", "Shrugger", "Lodger", "Drifter", "Brute"):
            check(f"lore who: {name} would answer", out, name)
        for name in ("Tilly", "Sage", "Hob", "Wren", "Fen", "Sal", "Mute"):
            check(f"lore who: {name} would not", out, absent=(name + ":", name + " (",))
        check("lore who: grouped by area, with the verdict", out, "Hubtown", "Garth (guard): answer", "7 would answer")
        out = chief.command("lore gilded pot who")
        check("lore who: heard lines are listed as heard", out, "Hob", "heard", "Sal", "Garth (guard): answer")
        out = chief.command("lore fence who")
        check("lore who: a person who is refused is listed as refuse", out, "Garth (guard): answer", "Fen (thief, child): answer")
        check("lore NPC: home, groups and exceptions", chief.command("lore pip"), "Pip", "home: room " + D + "hub/square, area Hubtown, region Vale", "groups: child", "knows: brass door")
        check("lore NPC: the subjects it knows", chief.command("lore pip"), "brass door: answer", "sun: answer")
        check("lore NPC: its role and a taciturn person", chief.command("lore garth"), "role: the gate guard, at the north gate", absent=("taciturn",))
        check("lore NPC: taciturn", chief.command("lore mute"), "taciturn: answers only its own topics")
        check("lore: the usage line", chief.command("lore"), "Usage:")

        # ================================================================ reload: an edited table
        os.remove(os.path.join(mudlib, "lore", "loretest.cs"))
        for _ in range(30):
            time.sleep(1)
            if "ROWS 0" in chief.command("lrows"):
                break
        check("reload: a removed table is dropped within a few seconds", chief.command("lrows"), "ROWS 0")
        check("reload: and the shrug is the old one again", ask(chief, "garth", "sun"), "Garth " + SHRUG)
        check("reload: the people and places made for free remain", ask(chief, "tilly", "garth"), "Garth? The gate guard")
    finally:
        proc.terminate()
        try:
            proc.wait(10)
        except Exception:
            proc.kill()
        log.close()
        if not os.environ.get("LESMUDOS_KEEP"):
            shutil.rmtree(work, ignore_errors=True)
    print(f"{len(h.failures)} failure(s)")
    sys.exit(1 if h.failures else 0)


if __name__ == "__main__":
    main()
