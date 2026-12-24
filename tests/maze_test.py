#!/usr/bin/env python3
"""Tests for mazes: rooms made from data, with no file of their own (docs/BUILDING.md, "A maze").

  1. Virtual objects: a cell loads under its own name with /std/maze_room as its program; a path that is not a cell (an ordinary missing file,
     a cell of solid rock, a row out of range, a level prefix in a maze of one level, a directory with no maze, a room's path, a maze in a
     wizard's home, a maze that does not load) fails exactly as a missing file does; only the master gets an answer from /secure/mazes;
     SetupVirtual cannot be called from outside; /std/maze_room loaded as itself is empty.
  2. The rooms: every cell's exits from its number, the entrance and the exit both ways, up and down, a OneWay, a Block, the shapes, a
     cell's own text, details, the area, light and the dark, credits; the text is the same after the room is rebuilt.
  3. Play: walking, `goto`, a player who quits in a cell comes back to it, `update` of a cell and of the maze file (the people stay, the
     rooms take the new text).
  4. What lives there: a cell's item and creature, the maze's spawns placed in cells, a wanderer that walks only inside the maze.
  5. Problems: a maze with an unmarked one-way opening still loads and lists it; a broken grid stops its load with the reason.
  6. Lint (check 22): one fixture for each rule, a good maze with no error, and real rooms that lead into a maze.
  7. Generated mazes: a seed gives the grid the Maze Designer page gives; a maze with no braid is perfect (every room reached, no loops); braid
     removes about the asked share of dead ends; links and cell notes; mistakes that stop the load; the largest maze loads. Reshape: not
     before its day, never with a player (or a dropped player's body) inside, then new passages with everything in the rooms still there.

Usage (after `dotnet build`):   LESMUDOS_TEST_PORT=5097 python3 tests/maze_test.py
"""
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "5097")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402

T = "/domains/mz/"
check = h.check

PROBE = r'''// @inherit /std/thing
public class MzProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { foreach (var v in new[] { "mload", "mcall", "mfind", "mwhere", "mrows" }) AddAction(v, Do); }
    private static object? Arg(string a) => int.TryParse(a, out var n) ? n : a;
    private static string Show(object? r) => r switch
    {
        List<string> l => "[" + string.Join(",", l) + "]",
        Dictionary<string, string> d => "{" + string.Join(",", d.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)) + "}",
        List<List<string>> ll => "[" + string.Join(";", ll.Select(x => string.Join(",", x))) + "]",
        _ => r?.ToString() ?? "null",
    };
    private bool Do(string args)
    {
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        try
        {
            switch (QueryVerb())
            {
                case "mload": { var ob = LoadObject(w[0]); Write($"M OK {ob.Name} {ob.ProgramPath} clone={ob.IsClone}\n"); return true; }
                case "mcall": Write("M " + Show(LoadObject(w[0]).Call(w[1], w.Skip(2).Select(Arg).ToArray())) + "\n"); return true;
                case "mrows": Write("M " + string.Join("/", LoadObject(w[0]).Call<List<string>>("QueryRows") ?? new List<string>()) + "\n"); return true;
                case "mfind": Write("M " + (FindObject(w[0])?.Name ?? "none") + "\n"); return true;
                case "mwhere":
                {
                    // where every creature of a program is, among the given maze's rooms and the rooms named after it
                    var found = new List<string>();
                    var maze = LoadObject(w[0]);
                    foreach (var path in maze.Call<List<string>>("QueryVirtualRooms") ?? new List<string>())
                        if (FindObject(path) is { } room)
                            foreach (var u in AllInventory(room)) if (u.IsAlive && u.ProgramPath == w[1]) found.Add(path.Substring(path.LastIndexOf('/') + 1));
                    Write("M [" + string.Join(",", found) + "]\n");
                    return true;
                }
            }
        }
        catch (MudRuntimeException e) { Write("M ERR " + e.Message + "\n"); }
        return true;
    }
}
'''

AREA = r'''// @inherit /std/area
public class MzArea : Area
{
    public override void Create()
    {
        AreaName = "The Knotwork";
        RegionName = "Testshire";
    }
}
'''

# A maze of one level, written the way the Maze Designer writes its .cs file (Name, Level rows, Entrance and Exit with named arguments,
# Cell(...).Short(...)), with the rest of the members after it.
#      west          down
#   r1c1 14 r1c2 10 r1c3 12          junction  corridor  bend
#   r2c1  5 r2c2  0 r2c3  5          corridor  rock      corridor
#   r3c1  3 r3c2 42 r3c3  9          bend      corridor  bend
KNOT_GRID = [[14, 10, 12], [5, 0, 5], [3, 42, 9]]
KNOT = r'''// @inherit /std/maze
using LesMudOS.Mudlib;

// The Knot: drawn in the Maze Designer.
public class Knot : Maze
{
    protected override void Define()
    {
        Name("The Knot");
        Level(
            "14,10,12",
            "5,0,5",
            "3,42,9");
        Entrance(cell: "r1c1", dir: "west", room: "/domains/mz/hall");
        Exit(cell: "r3c2", dir: "down", room: "/domains/mz/vault");
        Cell("r3c3").Short("A quiet corner").Long("The passage ends in a corner where the air is still.");
        // Shapes, details, senses, spawns.
        SetCredits("Test Builder", source: "a sketch on squared paper");
        Light(1);
        Shape("corridor", "A tunnel", "The tunnel runs on, close and low.", "The tunnel runs on between rough walls.", "The tunnel goes on and on.");
        Shape("bend", "A turn", "The tunnel turns a corner.");
        Shape("+down", "", "A shaft drops away into the dark.");
        Detail("walls,wall", "Rough walls, every stone like the last.");
        Cell("r3c3").Detail("corner", "Nothing but stone.").Item("/domains/mz/obj/pebble").Spawn("/domains/mz/mob/beetle");
        Cell("r2c3").Hide("coin", "/domains/mz/obj/pebble", 7, "rubble", "You find a pebble in the rubble.");
        Spawn(2, "/domains/mz/mob/rat");
        Wanderer("/domains/mz/mob/ferret", range: Self);
    }
}
'''

# Two levels, dark: up and down, a OneWay, a Block.
#   level 1:  l1r1c1 10 (west to the hall, east)   l1r1c2 40 (west, down)    row 2 rock
#   level 2:  l2r1c1 6 (east, south)               l2r1c2 24 (up, west)
#             l2r2c1 3 (north, east)               l2r2c2 9 (north: one way, west)
STACK = r'''// @inherit /std/maze

public class Stack : Maze
{
    protected override void Define()
    {
        Name("The Stack");
        Level("10,40",
              "0,0");
        Level("6,24",
              "3,9");
        Entrance("l1r1c1", "west", "/domains/mz/hall");
        Cell("l2r2c2").OneWay("north", because: "a ledge you can climb up but not down");
        Cell("l2r1c1").Block("east", "A fallen beam blocks the way east.");
        Smell("Wet stone.");
        Sound("Water drips somewhere.");
    }
}
'''

# Loads, but its r1c2 opens south into r2c2, which has no way back and is not marked: a problem, not a refusal.
LOOSE = r'''// @inherit /std/maze

public class Loose : Maze
{
    protected override void Define()
    {
        Level("10,12",
              "2,8");
        Entrance("r1c1", "west", "/domains/mz/hall");
    }
}
'''

BROKEN = r'''// @inherit /std/maze

public class Broken : Maze
{
    protected override void Define()
    {
        Level("10,12",
              "3");
        Entrance("r1c1", "west", "/domains/mz/hall");
    }
}
'''

# The grids that the Maze Designer page's Generate button makes, for (rows, columns, levels, seed, braid). The page opens the way in (west of the
# first cell) and the way out (east of the last) too, as the fixtures' links do.
PAGE_GRIDS = {
    "seeded": ((5, 6, 1, 2000, 0), ["12,2,14,10,12,4", "3,10,9,4,5,5", "6,10,10,13,5,5", "5,2,12,5,3,13", "3,10,9,3,10,11"]),
    "tiers": ((4, 5, 3, 77, 60), ["14,10,40,6,12", "37,36,6,9,5", "33,3,9,32,5", "34,10,10,10,9", "", "6,42,28,6,40", "17,52,3,11,8", "50,9,6,26,12",
                                  "18,10,9,34,9", "", "6,24,6,10,24", "3,24,5,6,12", "22,12,7,9,5", "1,3,9,18,11"]),
}


def generated(cls, size, extra=""):
    rows, cols, levels, seed, braid = size
    first, last = ("l1r1c1", f"l{levels}r{rows}c{cols}") if levels > 1 else ("r1c1", f"r{rows}c{cols}")
    return f'''// @inherit /std/maze
using LesMudOS.Mudlib;

public class {cls} : Maze
{{
    protected override void Define()
    {{
        Name("The {cls}");
        Generate(rows: {rows}, cols: {cols}, levels: {levels}, seed: {seed});
        {f"Braid({braid});" if braid else ""}
        Entrance(cell: "{first}", dir: "west", room: "/domains/mz/hall");
        Exit(cell: "{last}", dir: "east", room: "/domains/mz/vault");
        {extra}
    }}
}}
'''


# Mistakes in a generated maze, each with what the load says.
BAD_PLANS = {
    "both": ('Generate(3, 3); Level("8"); Entrance("r1c1", "west", "/domains/mz/hall");', "Level or Generate, not both"),
    "huge": ('Generate(31, 3); Entrance("r1c1", "west", "/domains/mz/hall");', "31 by 3 is not a size"),
    "deep": ('Generate(3, 3, 10); Entrance("l1r1c1", "west", "/domains/mz/hall");', "10 is not a number of levels"),
    "overbraid": ('Generate(3, 3); Braid(101); Entrance("r1c1", "west", "/domains/mz/hall");', "Braid(101) is not a percentage"),
    "underbraid": ('Generate(3, 3); Braid(-1); Entrance("r1c1", "west", "/domains/mz/hall");', "Braid(-1) is not a percentage"),
    "drawnbraid": ('Level("8"); Braid(10); Entrance("r1c1", "west", "/domains/mz/hall");', "Braid is only for a maze made with Generate"),
    "drawnshape": ('Level("8"); Reshape(); Entrance("r1c1", "west", "/domains/mz/hall");', "Reshape is only for a maze made with Generate"),
    "drop": ('Generate(3, 3); Entrance("r1c1", "west", "/domains/mz/hall"); Cell("r2c2").OneWay("north");', "OneWay and Block need a drawn maze"),
}


def rows_of(c, maze):
    """The maze's grid now, as QueryRows gives it."""
    return M(c, f"mrows {maze}").split("/")


def levels_of(rows):
    levels = [[]]
    for row in rows:
        if row:
            levels[-1].append([int(n) for n in row.split(",")])
        else:
            levels.append([])
    return levels


def survey(levels):
    """(rooms reached from the first, passages, dead ends, unmatched openings) of a grid given as levels of rows of numbers."""
    dirs = ((1, 4, 0, -1, 0), (2, 8, 0, 0, 1), (4, 1, 0, 1, 0), (8, 2, 0, 0, -1), (16, 32, -1, 0, 0), (32, 16, 1, 0, 0))
    nl, nr, nc = len(levels), len(levels[0]), len(levels[0][0])
    seen, todo, half, ends, loose = {(0, 0, 0)}, [(0, 0, 0)], 0, 0, 0
    for l in range(nl):
        for r in range(nr):
            for c in range(nc):
                inner = 0
                for bit, back, dl, dr, dc in dirs:
                    a_, b_, c_ = l + dl, r + dr, c + dc
                    if levels[l][r][c] & bit and 0 <= a_ < nl and 0 <= b_ < nr and 0 <= c_ < nc:
                        inner += 1
                        loose += not levels[a_][b_][c_] & back
                half += inner
                ends += inner == 1
    while todo:
        l, r, c = todo.pop()
        for bit, _back, dl, dr, dc in dirs:
            to = (l + dl, r + dr, c + dc)
            if levels[l][r][c] & bit and 0 <= to[0] < nl and 0 <= to[1] < nr and 0 <= to[2] < nc and to not in seen:
                seen.add(to)
                todo.append(to)
    return len(seen), half // 2, ends, loose


WIZMAZE = r'''// @inherit /std/maze

public class WizMaze : Maze
{
    protected override void Define() { Level("8"); Entrance("r1c1", "west", "/domains/mz/hall"); }
}
'''


def beast(cls, name, extra=""):
    return f'''// @inherit /std/monster
public class {cls} : Monster
{{
    public override void Create()
    {{
        Name = "{name}"; Ids.Add("{name.lower()}"); ShortDesc = "a {name.lower()}"; LongDesc = "A small creature of the knot.";
        Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite");
        Level = 1; MaxVitality = 50; DamageMin = 0; DamageMax = 0; ToHit = -100; XpValue = 1;
        AddCombatAction("bite", "Bite", preparation: 0, recovery: 5.0);
{extra}    }}
}}
'''


PEBBLE = r'''// @inherit /std/item
public class MzPebble : Item
{
    public override void Create() { Name = "pebble"; Ids.Add("pebble"); ShortDesc = "a pebble"; LongDesc = "A grey pebble."; }
}
'''


def room(cls, short, exits, extra=""):
    return a.room(cls, short, exits, reset=3000).replace("    }\n}\n", "    }\n" + extra + "}\n", 1)


def files():
    init = a.HALL_INIT.replace("/domains/ranktest/probe", T + "probe")
    return {
        T + "probe": PROBE, T + "area": AREA, T + "knot": KNOT, T + "stack": STACK, T + "loose": LOOSE, T + "broken": BROKEN,
        T + "hall": room("MzHall", "The Maze Hall", {"out": h.TOWN_SQUARE, "east": T + "knot/r1c1", "north": T + "stack/l1r1c1",
                                                      "south": T + "loose/r1c1", "down": T + "shifting/r1c1"}, extra=init),
        T + "vault": room("MzVault", "The Vault", {"up": T + "knot/r3c2", "out": T + "hall"}),
        T + "mob/rat": beast("MzRat", "Rat"),
        T + "mob/beetle": beast("MzBeetle", "Beetle"),
        T + "mob/ferret": beast("MzFerret", "Ferret", "        SetWander(10, 10);\n"),
        T + "obj/pebble": PEBBLE,
        **{T + name: generated(name.title(), size) for name, (size, _) in PAGE_GRIDS.items()},
        **{T + f"braid{pc}": generated(f"Braid{pc}", (20, 20, 1, 5, pc)) for pc in (0, 50, 100)},
        T + "vast": generated("Vast", (30, 30, 9, 3, 50)),
        T + "shifting": generated("Shifting", (6, 6, 1, 9, 20), 'Reshape(days: 1); Cell("r1c1").Short("The way in").Item("/domains/mz/obj/pebble"); Spawn(2, "/domains/mz/mob/rat");'),
        **{T + name: f"// @inherit /std/maze\n\npublic class Bad{name.title()} : Maze\n{{\n    protected override void Define() {{ {body} }}\n}}\n"
           for name, (body, _) in BAD_PLANS.items()},
    }


def tunnel_line(text):
    return next((l.strip() for l in text.splitlines() if "tunnel" in l.lower() and "A tunnel" != l.strip()), "")


def M(c, line):
    out = c.command(line)
    m = re.search(r"M (.*)", out)
    return m.group(1).strip() if m else out


def expected_exits(grid, maze, links):
    """What the knot's rooms must have, worked out here from the numbers."""
    dirs = (("north", 1, -1, 0), ("east", 2, 0, 1), ("south", 4, 1, 0), ("west", 8, 0, -1), ("up", 16, None, None), ("down", 32, None, None))
    out = {}
    for r, row in enumerate(grid):
        for c, n in enumerate(row):
            if not n:
                continue
            cid = f"r{r + 1}c{c + 1}"
            ex = {}
            for name, bit, dr, dc in dirs:
                if not n & bit:
                    continue
                if dr is not None and 0 <= r + dr < len(grid) and 0 <= c + dc < len(row):
                    if grid[r + dr][c + dc]:
                        ex[name] = f"{maze}/r{r + dr + 1}c{c + dc + 1}"
                elif (cid, name) in links:
                    ex[name] = links[(cid, name)]
            out[cid] = ex
    return out


def run(mudlib):
    w = h.Client("mzwiz")
    w.read_until("> ")
    check("the secret makes the first wizard", w.command("promote " + h.SECRET), "level 10 wizard")
    a.drain(w, 0.4)
    w.command("down")
    a.drain(w, 0.4)
    check("the wanderers' paces shortened for the test", M(w, "mcall /secure/population SetTestTimes 5 3 5 10"), "True")

    print("\n=== virtual objects")
    check("a cell loads under its own name, with the maze room's program, as a named object",
          M(w, f"mload {T}knot/r1c2"), f"OK {T}knot/r1c2 /std/maze_room clone=False")
    check("and it is found by that name", M(w, f"mfind {T}knot/r1c2"), f"{T}knot/r1c2")
    check("an ordinary missing file fails as it always has", M(w, f"mload {T}nosuch"), f"ERR No such file: {T}nosuch.cs")
    check("a cell of solid rock fails the same way", M(w, f"mload {T}knot/r2c2"), f"ERR No such file: {T}knot/r2c2.cs")
    check("a row out of range", M(w, f"mload {T}knot/r4c1"), f"ERR No such file: {T}knot/r4c1.cs")
    check("a column out of range", M(w, f"mload {T}knot/r1c9"), f"ERR No such file: {T}knot/r1c9.cs")
    check("a level prefix in a maze of one level", M(w, f"mload {T}knot/l1r1c1"), f"ERR No such file: {T}knot/l1r1c1.cs")
    check("a cell name with a leading zero", M(w, f"mload {T}knot/r01c1"), f"ERR No such file: {T}knot/r01c1.cs")
    check("a directory with no maze file", M(w, f"mload {T}nomaze/r1c1"), f"ERR No such file: {T}nomaze/r1c1.cs")
    check("under a room that is not a maze", M(w, f"mload {T}hall/r1c1"), f"ERR No such file: {T}hall/r1c1.cs")
    check("a maze in a wizard's home is real code's to refuse: no virtual rooms in sandbox space",
          M(w, "mload /wiz/mzwiz/wmaze/r1c1"), "ERR No such file: /wiz/mzwiz/wmaze/r1c1.cs")
    check("a maze whose grid is broken stops its own load, with the reason", M(w, f"mload {T}broken"), "ERR", "row 2 has 1 numbers, not 2")
    check("and has no rooms", M(w, f"mload {T}broken/r1c1"), f"ERR No such file: {T}broken/r1c1.cs")
    check("nobody but the master gets an answer from the register of mazes", M(w, f"mcall /secure/mazes VirtualProgram {T}knot/r1c1"), "null")
    M(w, f"mcall {T}knot/r1c2 SetupVirtual {T}knot/r3c3")
    check("SetupVirtual cannot be called with Call: the room is unchanged", M(w, f"mcall {T}knot/r1c2 QueryCell"), "r1c2")
    check("/std/maze_room loaded as itself is an empty room with no exits", M(w, "mcall /std/maze_room QueryExits"), "[]")
    time.sleep(1.0)
    rats = M(w, f"mwhere {T}knot {T}mob/rat")
    check("the maze's own spawns start with its first room: two rats, placed in its cells", str(len([x for x in rats.strip("[]").split(",") if x])), "2")

    print("\n=== the rooms")
    knot_links = {("r1c1", "west"): T + "hall", ("r3c2", "down"): T + "vault"}
    want = expected_exits(KNOT_GRID, T + "knot", knot_links)
    got_all, bad = {}, []
    for cid, ex in want.items():
        got = M(w, f"mcall {T}knot/{cid} QueryExits")
        names = sorted(x for x in got.strip("[]").split(",") if x)
        paths = {d: M(w, f"mcall {T}knot/{cid} QueryExitPath {d}") for d in names}
        got_all[cid] = paths
        if paths != ex:
            bad.append(f"{cid}: {paths} != {ex}")
    check(f"every one of the knot's {len(want)} rooms has the exits its number gives", "; ".join(bad) or "all right", "all right")
    check("the shapes: junction, corridor, bend",
          " ".join(M(w, f"mcall {T}knot QueryShape {cid}") for cid in ("r1c1", "r1c2", "r1c3", "r2c1", "r3c1", "r3c2")),
          "junction corridor bend corridor bend corridor")
    check("the maze lists no problems", M(w, f"mcall {T}knot QueryProblems"), "[]")
    check("the area is the maze file's directory's", M(w, f"mcall {T}knot/r2c1 QueryAreaName"), "The Knotwork")
    check("and so is the region", M(w, f"mcall {T}knot/r2c1 QueryRegionName"), "Testshire")
    check("the room carries the maze's credits", M(w, f"mcall {T}knot/r2c1 QueryCredits"), "Test Builder")
    check("a dark maze's room is dark", M(w, f"mcall {T}stack/l1r1c1 QueryLight"), "-1")
    check("a maze that says Light(1) is lit", M(w, f"mcall {T}knot/r2c1 QueryLight"), "1")

    w.command(f"goto {T}hall")
    a.drain(w, 0.3)
    text = w.command("east")
    check("the entrance: from the hall east into the junction", text, "A fork", "Obvious exits:")
    check("and from it west back to the hall", w.command("west"), "The Maze Hall")
    w.command("east")
    text = w.command("east")
    check("a corridor reads as its Shape, one of its lines", text, "A tunnel", "The tunnel")
    first = tunnel_line(w.command("look"))
    check("look at a maze detail", w.command("look at walls"), "Rough walls")
    check("`update` of a cell rebuilds it from its maze, with the people in it", w.command(f"update {T}knot/r1c2"),
          f"Replaced {T}knot/r1c2; moved 1 occupant(s) back in.")
    again = tunnel_line(w.command("look"))
    check("the text never changes between loads", "same" if again == first and first else f"{again!r} != {first!r}", "same")
    lines = {tunnel_line(M(w, f"mcall {T}knot QueryCellLong {cid}")) for cid in ("r1c2", "r2c1", "r2c3")}
    check("the maze's three corridors do not all read alike (one of three lines each, by a hash of the maze and the cell)", str(len(lines) > 1), "True")
    w.command("east")
    w.command("south")
    w.command("south")
    text = w.command("look")
    check("a cell's own text", text, "A quiet corner", "where the air is still")
    check("a cell's own detail", w.command("look at corner"), "Nothing but stone")
    check("the maze's detail in a cell with details of its own", w.command("look at walls"), "Rough walls")
    check("a cell's item lies there", text, "pebble")
    check("a cell's creature lives there", text, "beetle")
    w.command("west")
    text = w.command("look")
    check("a stair sentence from +down", text, "A shaft drops away into the dark.")
    check("the exit: down to the vault", w.command("down"), "The Vault")
    check("and the vault's way back up", w.command("up"), "A tunnel")
    check("goto a cell", w.command(f"goto {T}knot/r2c3"), "A tunnel")
    check("a cell's hidden thing is the maze's", M(w, f"mcall {T}knot QueryCellHidden r2c3"), "coin,/domains/mz/obj/pebble,7,rubble")

    print("\n=== levels, one-way and blocked openings")
    w.command(f"goto {T}stack/l1r1c1")
    check("the stack's entrance is the first level's cell", M(w, f"mcall {T}stack/l1r1c1 QueryExitPath west"), T + "hall")
    w.command(f"goto {T}stack/l1r1c2")
    check("down to the same row and column on the level below", M(w, "mcall " + T + "stack/l1r1c2 QueryExitPath down"), T + "stack/l2r1c2")
    w.command("down")
    check("there, up", M(w, f"mcall {T}stack/l2r1c2 QueryExitPath up"), T + "stack/l1r1c2")
    check("the one-way opening goes one way only: no south from the cell above it", M(w, f"mcall {T}stack/l2r1c2 QueryExitPath south"), "null")
    check("its north goes up", M(w, f"mcall {T}stack/l2r2c2 QueryExitPath north"), T + "stack/l2r1c2")
    w.command(f"goto {T}stack/l2r1c1")
    check("a blocked opening says its line", w.command("east"), "A fallen beam blocks the way east.")
    check("and keeps the walker where they were", M(w, f"mcall {T}stack/l2r1c1 QueryCell"), "l2r1c1")
    check("its exit is still listed", M(w, f"mcall {T}stack/l2r1c1 QueryExits"), "east")
    check("the dark gives the maze's smell and sound", M(w, f"mcall {T}stack QueryDarkDesc"), "Wet stone. Water drips somewhere.")
    check("a marked OneWay is no problem", M(w, f"mcall {T}stack QueryProblems"), "[]")
    check("an unmarked one loads but is listed", M(w, f"mcall {T}loose QueryProblems"), "r1c2 opens south into r2c2, which has no way back")
    check("and its rooms are made all the same", M(w, f"mload {T}loose/r2c2"), f"OK {T}loose/r2c2")

    print("\n=== what lives in the maze")
    spawned = M(w, f"mcall {T}knot QuerySpawned")
    check("the maze knows them, and the wanderer", spawned, f"{T}mob/rat@{T}knot/r", f"{T}mob/ferret@{T}knot/r")
    w.command(f"goto {T}knot/r2c1")  # a player in the maze keeps it awake
    a.drain(w, 0.3)
    seen = []
    for _ in range(40):
        time.sleep(0.5)
        seen += re.findall(re.escape(T) + r"mob/ferret@(\S+?)(?:,|\]|$)", M(w, f"mcall {T}knot QuerySpawned"))
    check("the wanderer walks", str(len(set(seen)) > 1), "True")
    check("and only in the maze's rooms (never out to the hall or the vault)",
          ", ".join(x for x in seen if not re.fullmatch(re.escape(T) + r"knot/r\dc\d", x)) or "all in the maze", "all in the maze")

    print("\n=== saved logins")
    ann = h.Client("mzann")
    ann.read_until("> ")
    ann.command("down")  # the town square leads down to the hall
    ann.command("east")
    check("a player walks into the maze", ann.command("east"), "A tunnel")
    ann.send("quit")
    ann.read_until("Goodbye")
    ann = h.Client("mzann")
    ann.read_until("> ")
    text = ann.command("look")
    check("and comes back to the same cell at the next login", text, "A tunnel", "Obvious exits:")
    check("the very cell: its exits are r1c2's", text, "east", "west", absent=("north",))
    ann.send("quit")
    ann.read_until("Goodbye")

    print("\n=== updating the maze file")
    w.command(f"goto {T}knot/r1c2")
    a.drain(w, 0.3)
    h.edit(mudlib, T + "knot", '"The tunnel runs on, close and low.", "The tunnel runs on between rough walls.", "The tunnel goes on and on."',
           '"A new line for every tunnel."')
    text = w.command(f"update {T}knot")
    check("`update` of the maze recompiles it and rebuilds its loaded rooms", text, f"Recompiled {T}knot", f"Replaced {T}knot/r1c2; moved 1 occupant(s) back in.")
    check("the people stay in their room", M(w, f"mcall {T}knot/r1c2 QueryCell"), "r1c2")
    check("which reads from the new maze", w.command("look"), "A new line for every tunnel.")
    generated_mazes(w)
    return w


def generated_mazes(w):
    print("\n=== generated mazes")
    for name, (size, grid) in PAGE_GRIDS.items():
        check(f"the seed gives the Maze Designer's own grid ({name}: {size})", "/".join(rows_of(w, T + name)), "/".join(grid))
        check(f"{name}: no problems", M(w, f"mcall {T}{name} QueryProblems"), "[]")
    w.command(f"update {T}seeded")
    check("and the same one again when it is loaded anew", "/".join(rows_of(w, T + "seeded")), "/".join(PAGE_GRIDS["seeded"][1]))
    check("the way in was opened for it", M(w, f"mcall {T}seeded/r1c1 QueryExitPath west"), T + "hall")
    check("and the way out", M(w, f"mcall {T}seeded/r5c6 QueryExitPath east"), T + "vault")
    ends = {}
    for pc in (0, 50, 100):
        reached, passages, ends[pc], loose = survey(levels_of(rows_of(w, T + f"braid{pc}")))
        check(f"braid {pc}: every room is reached and every opening matched", f"{reached} {loose}", "400 0")
        if pc == 0:
            check("with no braid the maze is perfect: one passage fewer than its rooms, so no loops", str(passages), "399")
        else:
            check(f"braid {pc}: there are loops", str(passages > 399), "True")
    left = ends[50] / ends[0]
    check(f"braid 50 removes about half the dead ends ({ends[0]} to {ends[50]})", str(0.35 <= left <= 0.65), "True")
    check("braid 100 leaves none", str(ends[100]), "0")
    t0 = time.time()
    reached, _, _, loose = survey(levels_of(rows_of(w, T + "vast")))
    check(f"the largest maze there may be loads, and is whole ({time.time() - t0:.1f} s)", f"{reached} {loose}", "8100 0")
    for name, (_, why) in BAD_PLANS.items():
        check(f"a mistake stops the load: {name}", M(w, f"mload {T}{name}"), "ERR", why)

    print("\n=== a maze that reshapes")
    S = T + "shifting"
    before = rows_of(w, S)
    check("a new shape is not due on its own day", M(w, f"mcall {S} TryReshape"), "not due")
    w.command(f"goto {S}/r4c4")
    w.command(f"clone {T}obj/pebble")
    w.command("drop pebble")
    ann = h.Client("mzann")
    ann.read_until("> ")
    ann.command("west")  # out of the knot, where she quit
    check("a player comes back to the hall", ann.command("west"), "The Maze Hall")
    ann.command("down")
    first = next(d for d, bit in (("north", 1), ("east", 2), ("south", 4)) if int(before[0].split(",")[0]) & bit)
    ann.command(first)
    ann.command({"north": "south", "east": "west", "south": "north"}[first])
    check("in the dark she knows the way she has used", ways_in_dark(ann), first)
    time.sleep(1.0)
    rats = M(w, f"mcall {S} QuerySpawned")
    check("the maze's creatures are in it", str(rats.count("mob/rat@")), "2")
    w.command(f"goto {T}hall")  # the wizard would count as a player inside
    check("the calendar moved a day for the test", M(w, f"mcall {S} SetTestDays 1"), "True")
    check("a new shape is due, but a player is inside", M(w, f"mcall {S} TryReshape"), "occupied")
    check("nothing has changed", str(rows_of(w, S) == before), "True")
    ann.sock.close()
    time.sleep(1.0)
    check("nor does it with only the body of a dropped player inside", M(w, f"mcall {S} TryReshape"), "occupied")
    ann = h.Client("mzann")
    ann.read_until("> ")
    check("the player comes back to the body and walks out", ann.command("west"), "The Maze Hall")
    check("the maze is empty: it takes its new shape", M(w, f"mcall {S} TryReshape"), "reshaped")
    after = rows_of(w, S)
    check("which is another one", str(after != before), "True")
    reached, _, _, loose = survey(levels_of(after))
    check("every room of it is reached, every opening matched", f"{reached} {loose}", "36 0")
    check("once a day only", M(w, f"mcall {S} TryReshape"), "not due")
    want = expected_exits(levels_of(after)[0], S, {("r1c1", "west"): T + "hall", ("r6c6", "east"): T + "vault"})
    bad = []
    for cid in ("r1c1", "r4c4"):  # both were loaded before
        for d in ("north", "east", "south", "west"):
            got = M(w, f"mcall {S}/{cid} QueryExitPath {d}")
            if got != want[cid].get(d, "null"):
                bad.append(f"{cid} {d}: {got}")
    check("rooms that were loaded have the new openings", "; ".join(bad) or "all right", "all right")
    check("and the short text of their new shape", M(w, f"mcall {S}/r4c4 Short"),
          M(w, f"mcall {S} QueryCellShort r4c4"))
    check("the creatures are where they were", M(w, f"mcall {S} QuerySpawned"), rats)
    check("the way in, from the hall", ann.command("down"), "way in")
    check("the ways she knew are forgotten: only the way she came by", ways_in_dark(ann), "west", absent=(first,))
    check("what was dropped in a room still lies there", M(w, f"mwhere {S} {T}obj/pebble"), "r4c4")
    M(w, f"mcall {S} SetTestDays 0")
    ann.send("quit")
    ann.read_until("Goodbye")


def ways_in_dark(c):
    """The exits a dark room admits to, in alphabetical order."""
    text = c.command("look")
    return " ".join(d for d in ("east", "north", "south", "west") if re.search(rf"\b{d}\b", text))


LINT_STD = {
    "std/thing": "public class Thing : MudObject { }\n",
    "std/room": "// @inherit /std/thing\npublic abstract class Room : Thing { }\n",
    "std/monster": "// @inherit /std/thing\npublic class Monster : Thing { }\n",
    "std/maze": "public abstract class Maze : MudObject { }\n",
}

LINT_MAZE = '''// @inherit /std/maze
public class L{cls} : Maze
{{
    protected override void Define()
    {{
{body}
    }}
}}
'''


def step_lint():
    print("\n=== lint")
    work = tempfile.mkdtemp(prefix="lesmudos-mazelint-")
    try:
        for path, src in LINT_STD.items():
            os.makedirs(os.path.join(work, os.path.dirname(path)), exist_ok=True)
            open(os.path.join(work, path + ".cs"), "w").write(src)
        os.makedirs(os.path.join(work, "secure"), exist_ok=True)
        for fn in ("tags", "blows"):
            shutil.copy(os.path.join(h.ROOT, "mudlib", "secure", fn + ".cs"), os.path.join(work, "secure", fn + ".cs"))
        d = os.path.join(work, "domains", "lm")
        os.makedirs(os.path.join(d, "stray"))
        rooms = {
            # the good maze's two real rooms, with their ways back; "gate" leads into the maze's middle by an ordinary exit
            "porch": {"in": "/domains/lm/good/r1c1"},
            "cellar": {"up": "/domains/lm/good/r2c2"},
            "gate": {"in": "/domains/lm/good/r1c2"},
            "noback": {"out": "/domains/lm/porch"},
            "lobby": {"in": "/domains/lm/grown/l1r1c1"},
            "ghostgate": {"in": "/domains/lm/good/r9c9"},
        }
        for name, exits in rooms.items():
            ex = "".join(f' Exits["{k}"] = "{v}";' for k, v in exits.items())
            open(os.path.join(d, name + ".cs"), "w").write(f'// @inherit /std/room\npublic class Lm{name.title()} : Room {{ public override void Create() {{ ShortDesc = "R"; LongDesc = "A room.";{ex} AddDetail("room", "A room."); }} }}\n')
        open(os.path.join(d, "mob.cs"), "w").write('// @inherit /std/monster\npublic class LmMob : Monster { public override void Create() { Name = "Mob"; Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite"); SetWander(30, 60); } }\n')
        open(os.path.join(d, "still.cs"), "w").write('// @inherit /std/monster\npublic class LmStill : Monster { public override void Create() { Name = "Still"; Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite"); } }\n')
        open(os.path.join(d, "stray", "r1c1.cs"), "w").write('// @inherit /std/room\npublic class LmStrayCell : Room { public override void Create() { ShortDesc = "R"; LongDesc = "A room."; Exits["out"] = "/domains/lm/porch"; } }\n')
        mazes = {
            # r1c1 west to the porch, east; r1c2 west, south; r2c1 east (the gate's cell has its way back by r2c2); r2c2 north, west, down to the cellar
            "good": '''Level("10,12", "2,41");
        Entrance(cell: "r1c1", dir: "west", room: "/domains/lm/porch");
        Exit(cell: "r2c2", dir: "down", room: "/domains/lm/cellar");
        Spawn(1, "/domains/lm/mob");
        Wanderer("/domains/lm/mob", range: Self);''',
            "ragged": 'Level("10,4", "3"); Entrance("r1c1", "west", "/domains/lm/porch");',
            "sizes": 'Level("10,4", "1,0"); Level("1"); Entrance("l1r1c1", "west", "/domains/lm/porch");',
            "big": 'Level("72"); Entrance("r1c1", "west", "/domains/lm/porch");',
            "oneway": 'Level("10,4", "0,1"); Entrance("r1c1", "west", "/domains/lm/porch");',
            "marked": 'Level("10,4", "0,1"); Entrance("r1c1", "west", "/domains/lm/porch"); Cell("r1c1").OneWay("east", because: "a drop");',
            "edge": 'Level("9"); Entrance("r1c1", "west", "/domains/lm/porch");',
            "rock": 'Level("12", "0"); Entrance("r1c1", "west", "/domains/lm/porch");',
            "island": 'Level("8,0,2", "0,0,8"); Entrance("r1c1", "west", "/domains/lm/porch");',
            "trap": 'Level("10,4", "0,1"); Level("0,0", "0,0"); Entrance("l1r1c1", "west", "/domains/lm/porch"); Cell("l1r1c1").OneWay("east");',
            "noentry": 'Level("2,8");',
            "lost": 'Level("8"); Entrance("r1c1", "west", "/domains/lm/nowhere");',
            "noway": 'Level("8"); Entrance("r1c1", "west", "/domains/lm/noback");',
            "inward": 'Level("10,8"); Entrance("r1c1", "east", "/domains/lm/porch");',
            "stray": 'Level("8"); Entrance("r1c1", "west", "/domains/lm/porch");',
            "spawny": 'Level("8"); Entrance("r1c1", "west", "/domains/lm/porch"); Spawn(1, "/domains/lm/ghost"); Cell("r1c1").Item("/domains/lm/nothing");',
            "standing": 'Level("8"); Entrance("r1c1", "west", "/domains/lm/porch"); Wanderer("/domains/lm/still");',
            "grown": '''Generate(rows: 3, cols: 4, levels: 2, seed: 7); Braid(30); Reshape(days: 2);
        Entrance(cell: "l1r1c1", dir: "west", room: "/domains/lm/lobby");
        Cell("l2r3c4").Short("The far end").Item("/domains/lm/mob");''',
            "grownin": 'Generate(3, 3); Entrance("r1c1", "east", "/domains/lm/porch");',
            "grownno": 'Generate(3, 3);',
            "growncell": 'Generate(3, 3); Entrance("r1c1", "west", "/domains/lm/porch"); Cell("r4c1").Short("Out");',
            "grownbig": 'Generate(3, 31, 10); Braid(200); Reshape(0); Entrance("r1c1", "west", "/domains/lm/porch");',
            "growndrop": 'Generate(3, 3); Entrance("r1c1", "west", "/domains/lm/porch"); Cell("r2c2").Block("north", "No.");',
            "grownboth": 'Generate(3, 3); Level("8"); Entrance("r1c1", "west", "/domains/lm/porch");',
            "grownodd": 'Generate(3, Size); Entrance("r1c1", "west", "/domains/lm/porch");',
            "drawnbraid": 'Level("8"); Braid(20); Entrance("r1c1", "west", "/domains/lm/porch");',
            "badcell": 'Level("8,0"); Entrance("r1c1", "west", "/domains/lm/porch"); Cell("r1c2").Short("Rock"); Cell("r1c1").Block("south", "No.");',
        }
        for name, body in mazes.items():
            open(os.path.join(d, name + ".cs"), "w").write(LINT_MAZE.format(cls=name.title(), body="        " + body))
        out = subprocess.run([sys.executable, os.path.join(h.ROOT, "tests", "lint_area.py"), "--mudlib", work, "/domains/lm/"], capture_output=True, text=True).stdout
        lines = lambda n: "\n".join(l for l in out.splitlines() if f"/domains/lm/{n}:" in l)
        check("lint: a good maze draws no error and no warning", lines("good"), absent=("ERROR", "WARN"))
        check("lint: real rooms that lead into a maze's rooms draw no 'does not exist' and no 'no exit back'",
              lines("porch") + lines("cellar"), absent=("does not exist", "no exit back"))
        check("lint: a room whose exit into the maze has no way back from the cell is warned of", lines("gate"), "WARN", "/domains/lm/good/r1c2 has no exit back", absent=("does not exist",))
        check("lint: an exit to a cell that is not there does not exist", lines("ghostgate"), "ERROR", "/domains/lm/good/r9c9, which does not exist")
        check("lint: rows of different lengths", lines("ragged"), "ERROR", "row 2 has 1 numbers, not 2")
        check("lint: levels of different sizes", lines("sizes"), "ERROR", "level 2 has 1 rows, level 1 has 2")
        check("lint: a number above 63", lines("big"), "ERROR", "72 is not a number from 0 to 63")
        check("lint: an opening with no way back", lines("oneway"), "ERROR", "r1c1 opens east into r1c2, which has no way back")
        check("lint: the same, marked OneWay, is no error", lines("marked"), absent=("which has no way back",))
        check("lint: an opening off the edge that no link uses", lines("edge"), "ERROR", "r1c1 opens north out of the maze")
        check("lint: an opening into solid rock", lines("rock"), "ERROR", "r1c1 opens south into solid rock")
        check("lint: a cell that cannot be reached", lines("island"), "ERROR", "r1c3 cannot be reached from an entrance", "r2c3 cannot be reached")
        check("lint: a cell with no way back past a marked OneWay is a warning (in a maze of two levels)", lines("trap"), "WARN", "l1r1c2 has no way back to an entrance (past a OneWay)", absent=("which has no way back",))
        check("lint: a maze with no entrance", lines("noentry"), "ERROR", "no Entrance")
        check("lint: an entrance's room that does not exist", lines("lost"), "ERROR", "the room /domains/lm/nowhere does not exist")
        check("lint: an entrance's room with no way back", lines("noway"), "ERROR", "has no way back to /domains/lm/noway/r1c1")
        check("lint: an entrance on an opening that leads to another cell", lines("inward"), "ERROR", "Entrance at r1c1: east leads to r1c2, not out of the maze")
        check("lint: a file in the maze's directory", lines("stray"), "ERROR", "/domains/lm/stray/r1c1 is a file in the maze's directory")
        check("lint: spawn and item paths that do not exist", lines("spawny"), "spawn or item /domains/lm/ghost does not exist", "spawn or item /domains/lm/nothing does not exist")
        check("lint: a wanderer that does not wander", lines("standing"), "WARN", "does not call SetWander")
        check("lint: a Cell on solid rock", lines("badcell"), "ERROR", 'Cell("r1c2") is not a cell')
        check("lint: a good generated maze draws no error and no warning", lines("grown"), absent=("ERROR", "WARN"))
        check("lint: nor does the real room that leads into it", lines("lobby"), absent=("does not exist", "no exit back"))
        check("lint: a generated maze's entrance on an inner side", lines("grownin"), "ERROR", "east leads to r1c2, not out of the maze")
        check("lint: a generated maze with no entrance", lines("grownno"), "ERROR", "no Entrance")
        check("lint: a cell outside a generated maze", lines("growncell"), "ERROR", 'Cell("r4c1") is not a cell')
        check("lint: sizes, levels, braid and days out of range", lines("grownbig"), "3 by 31 is not a size", "10 is not a number of levels", "Braid(200)", "Reshape(0)")
        check("lint: a Block in a generated maze", lines("growndrop"), "ERROR", "OneWay and Block need a drawn maze")
        check("lint: Level and Generate together", lines("grownboth"), "ERROR", "Level or Generate, not both")
        check("lint: a size that is not a plain number", lines("grownodd"), "ERROR", "Generate: cols is not a plain whole number")
        check("lint: Braid in a drawn maze", lines("drawnbraid"), "ERROR", "Braid is only for a maze made with Generate")
        check("lint: the engine's own mudlib draws no error", subprocess.run([sys.executable, os.path.join(h.ROOT, "tests", "lint_area.py")], capture_output=True, text=True).stdout, "0 error(s)")
    finally:
        shutil.rmtree(work, ignore_errors=True)


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-maze-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    for sub in ("mob", "obj", "nomaze"):
        os.makedirs(os.path.join(mudlib, "domains", "mz", sub), exist_ok=True)
    os.makedirs(os.path.join(mudlib, "wiz", "mzwiz"), exist_ok=True)
    h.write(mudlib, "/wiz/mzwiz/wmaze", WIZMAZE)
    for path, src in files().items():
        h.write(mudlib, path, src)
    h.edit(mudlib, h.TOWN_SQUARE, 'Exits["north"]', f'Exits["down"] = "{T}hall";\n        Exits["north"]')
    step_lint()
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        w = run(mudlib)
        w.command("shutdown")
        time.sleep(1.5)
        log.flush()
        logged = open(os.path.join(work, "driver.log")).read()
        check("the driver logged no errors", "ok" if "ERROR" not in logged else logged[logged.index("ERROR"):][:800], "ok")
    finally:
        proc.kill()
        log.close()
        if h.failures:
            print("\n--- driver log ---")
            print(open(os.path.join(work, "driver.log")).read()[-4000:])
        shutil.rmtree(work, ignore_errors=True)
    print(f"\nwhole test {time.time() - started:.0f} s")
    print(f"{len(h.failures)} failure(s)")
    return 1 if h.failures else 0


if __name__ == "__main__":
    sys.exit(main())
