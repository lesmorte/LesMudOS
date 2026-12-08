#!/usr/bin/env python3
"""End-to-end test of authorship credits and the `credit` command (docs/BUILDING.md, "Credits").

Starts the driver against a temporary copy of the mudlib (the demo Town) and adds a small test area under /domains/ctest: an area.cs that names
the area and credits its maker, a room with its own credits (two authors, a source, a period and a note), a room with none, an item with its own
credits, an item with none and a creature with its own. A new character then types `credit`, `credit THING`, `credit here`, `credit room`,
`credits all`, an unknown thing, and `help credits`.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4877 python3 tests/credits_test.py
"""
import os
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4877")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import testlib as a  # noqa: E402
import smoke_test as h  # noqa: E402

SQUARE = "/domains/town/square"
AREA = """// @inherit /std/area
public class CtestArea : Area
{
    public override void Create()
    {
        AreaName = "The Test Yard";
        RegionName = "Testland";
        SetCredits("Yard Maker", from: "the year 2003");
    }
}
"""
YARD = """// @inherit /std/room
public class CtestYard : Room
{
    public override void Create()
    {
        ShortDesc = "The Test Yard";
        LongDesc = "A yard made for the credits test.";
        Exits["west"] = "/domains/town/square";
        Exits["east"] = "/domains/ctest/lane";
        SetCredits("Ada Quill, Ben Hart", source: "the old yard map", from: "the first draft, 2003", note: "redrawn for this test");
        MoveObject(CloneObject("/domains/ctest/obj/lamp"), Self);
        MoveObject(CloneObject("/domains/ctest/obj/rock"), Self);
        MoveObject(CloneObject("/domains/ctest/guard"), Self);
    }
}
"""
LANE = """// @inherit /std/room
public class CtestLane : Room
{
    public override void Create()
    {
        ShortDesc = "The Test Lane";
        LongDesc = "A lane with no credits of its own.";
        Exits["west"] = "/domains/ctest/yard";
    }
}
"""
LAMP = """// @inherit /std/item
public class CtestLamp : Item
{
    public override void Create()
    {
        Name = "test lamp"; Ids.Add("lamp"); ShortDesc = "a test lamp"; LongDesc = "A lamp for the test.";
        SetCredits("Cy Lamp", source: "lamp.txt");
    }
}
"""
ROCK = """// @inherit /std/item
public class CtestRock : Item
{
    public override void Create()
    {
        Name = "test rock"; Ids.Add("rock"); ShortDesc = "a test rock"; LongDesc = "A rock for the test.";
    }
}
"""
GUARD = """// @inherit /std/npc
public class CtestGuard : Npc
{
    public override void Create()
    {
        Name = "Gus"; Ids.Add("gus"); Ids.Add("guard"); ShortDesc = "Gus the test guard"; LongDesc = "Gus stands in the test yard.";
        Level = 1; MaxVitality = 10;
        SetCredits("Gus Maker", note: "a creature");
    }
}
"""


def check(label, text, *expected, absent=()):
    h.check(label, text, *expected, absent=absent)


def run():
    c = h.Client("Creda")
    out = c.command("credit")
    check("credit in a room with no credits of its own: the world's default is named", out, "Credits for", "Made by:", "nobody is named")
    check("a room outside every named area says so for `credits all`", c.command("credits all"), "not part of a named area")
    c.command("yard")
    out = c.command("credit")
    check("credit in the yard: its own authors, source, period and note", out, "Credits for The Test Yard:", "Made by:  Ada Quill, Ben Hart", "Source:   the old yard map",
          "Period:   the first draft, 2003", "Note:     redrawn for this test", "Part of The Test Yard: Yard Maker, the year 2003.", absent=("nobody is named",))
    check("`credits` is the same command", c.command("credits here"), "Made by:  Ada Quill, Ben Hart")
    check("`credit room` means the room", c.command("credit room"), "Made by:  Ada Quill, Ben Hart")
    check("credit lamp: an item here", c.command("credit lamp"), "Credits for a test lamp:", "Made by:  Cy Lamp", "Source:   lamp.txt")
    check("credit gus: a creature here", c.command("credit gus"), "Made by:  Gus Maker", "Note:     a creature")
    out = c.command("credit rock")
    check("credit rock: an item with none takes its area's credit", out, "Made by:  Yard Maker", "nobody is named", "The Test Yard")
    c.command("get lamp")
    check("credit lamp: a carried item", c.command("credit lamp"), "Made by:  Cy Lamp")
    check("credits all: every name once, sorted, with how many files", c.command("credits all"), "Credits for The Test Yard:", "Ada Quill: 1 file", "Ben Hart: 1 file", "Cy Lamp: 1 file", "Gus Maker: 1 file", "Yard Maker: 3 files")
    out = c.command("credits all")
    check("sorted by name", "ok" if out.index("Ada Quill") < out.index("Ben Hart") < out.index("Cy Lamp") < out.index("Gus Maker") < out.index("Yard Maker") else out, "ok")
    c.command("east")
    check("credit in the lane: the area's credit", c.command("credit"), "Made by:  Yard Maker", "nobody is named")
    check("an unknown thing is refused", c.command("credit unicorn"), "You see no such thing here.")
    check("help credits exists", c.command("help credits"), "credit", "credits all")
    check("the command list names it", c.command("help"), "credit")
    c.send("quit")


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-credits-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    if not h.has(mudlib, SQUARE):
        print("skipped: this tree has no demo Town (a game's own tests cover its credits)")
        shutil.rmtree(work, ignore_errors=True)
        return 0
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "ctest", "obj"), exist_ok=True)
    h.write(mudlib, "/domains/ctest/area", AREA)
    h.write(mudlib, "/domains/ctest/yard", YARD)
    h.write(mudlib, "/domains/ctest/lane", LANE)
    h.write(mudlib, "/domains/ctest/obj/lamp", LAMP)
    h.write(mudlib, "/domains/ctest/obj/rock", ROCK)
    h.write(mudlib, "/domains/ctest/guard", GUARD)
    h.edit(mudlib, SQUARE, 'Exits["north"] = "/domains/town/tavern";', 'Exits["north"] = "/domains/town/tavern";\n        Exits["yard"] = "/domains/ctest/yard";')
    proc, log = a.start_driver(work, mudlib)
    try:
        run()
        time.sleep(1)
        log.flush()
        logged = open(os.path.join(work, "driver.log")).read()
        check("the driver logged no errors", "ok" if "ERROR" not in logged else logged[logged.index("ERROR"):][:1200], "ok")
    finally:
        proc.kill()
        log.close()
        if h.failures:
            print("\n--- driver log ---")
            print(open(os.path.join(work, "driver.log")).read()[-4000:])
        shutil.rmtree(work, ignore_errors=True)
    print(f"\n{len(h.failures)} failure(s)")
    return 1 if h.failures else 0


if __name__ == "__main__":
    sys.exit(main())
