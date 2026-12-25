#!/usr/bin/env python3
"""Experience for discoveries (docs/GAMES.md): an event type with xp=N pays each credited character once for each subject, capped by the world's
DiscoveryXpShare; the crafting daemon reports the first make of a recipe.

Starts the driver twice on one temporary copy of the mudlib: a world that sets no share (nothing is paid), and one with a twentieth.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4891 python3 tests/discovery_xp_test.py
"""
import os
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4891")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check
D = "/domains/dxptest/"

HALL = """// @inherit /std/room
public class DxpHall : Room
{
    public override void Create()
    {
        ShortDesc = "The Finding Hall";
        LongDesc = "A room made for the discovery experience test.";
        ResetSeconds = 3000;
    }
    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        AddAction("reward", a => { who.Call("AddXp", int.Parse(a.Trim())); return true; });
        AddAction("find", a => { var w = a.Split(' '); Write("REPORT " + LoadObject("/secure/events").Call<string>("Report", w[0], who, new List<ObjectRef> { who }, Self, w[1], new Dictionary<string, string>()) + "\\n"); return true; });
        AddAction("faults", a => { Write("FAULTS " + string.Join("; ", LoadObject("/secure/events").Call<List<string>>("QueryCatalogueErrors")!) + "\\n"); return true; });
        AddAction("teach", a => { Write("TAUGHT " + LoadObject("/secure/crafting").Call<string>("Teach", who, a.Trim()) + "\\n"); return true; });
        AddAction("reeds", a => { for (var i = 0; i < 4; i++) foreach (var m in new[] { "reed", "cord" }) MoveObject(CloneObject("/domains/dxptest/" + m), who); Write("REEDS\\n"); return true; });
    }
}
"""

ITEM = """// @inherit /std/material
public class Dxp%s : Material
{
    public override void Create()
    {
        Name = "%s"; Ids.Add("%s"); ShortDesc = "a %s"; Plural = "%ss"; LongDesc = "A %s, made for a test."; Value = 1;
    }
}
"""

EVENTS = """public class Events%s : MudObject
{
    public List<string> Definitions() => new()
    {
%s
    };
}
"""


def group(cls, *definitions):
    return EVENTS % (cls, "\n".join('        @"' + d + '",' for d in definitions))


CRAFT_DATA = """// @inherit /std/craft_data
public class DxpMaterials : CraftData
{
    public override void Create() { Proficiency("plaiting", "Plaiting", "crafting", "Reeds."); Difficulty("simple", 0); Material("reed", "/domains/dxptest/reed", "plant"); Material("cord", "/domains/dxptest/cord", "fibre"); }
}
"""
RECIPES = """// @inherit /std/recipe_set
public class DxpRecipes : RecipeSet
{
    public override void Create()
    {
        Recipe("reed_mat", "Reed Mat").Needs("reed").Skill("plaiting", "simple").Makes("/domains/dxptest/mat").Description("Plait a reed.");
        Recipe("reed_flute", "Reed Flute").Needs("reed").Needs("cord").Skill("plaiting", "simple").Makes("/domains/dxptest/flute").Discovery("rare").Description("Cut a reed.");
    }
}
"""


def config(mudlib, extra=""):
    h.write(mudlib, "/world/config", f"""// @inherit /std/world
public class WorldConfig : World
{{
    public override void Create()
    {{
        StartRoom = "{D}hall"; RespawnRoom = "{D}hall"; VoidExit = "{D}hall"; Guidepost = "";
{extra}
    }}
}}
""")


def make(c, name):
    """Craft something and wait for it: everything read, the late lines included."""
    return c.command("craft " + name) + t.quiet(c, 6)


def find(c, event, subject):
    return c.command(f"find {event} {subject}") + t.quiet(c, 0.6)


def session(work, mudlib, body):
    proc, log = t.start_driver(work, mudlib)
    try:
        body()
        log.flush()
        errors = [ln for ln in open(os.path.join(work, "driver.log")) if " ERROR " in ln]
        check("no error logged", "ok" if not errors else "".join(errors)[:800], "ok")
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=15)
        except Exception:
            proc.kill()
        log.close()
        if h.failures:
            print(open(os.path.join(work, "driver.log")).read()[-2500:])


def login(name):
    c = h.Client(name)
    c.read_until("> ")
    t.quiet(c, 0.5)
    return c


def off():
    print("--- a world that sets no share")
    c = login("anna")
    out = find(c, "find.place", "cave")
    check("off: the event is recorded", out, "REPORT ok")
    check("off: and pays no experience", "paid" if "experience" in out else "nothing", "nothing")
    c.command("quit", marker="Goodbye", timeout=5)


def on():
    print("--- a world with a twentieth")
    c = login("beth")
    check("level 1: the cap is a twentieth of 100", find(c, "find.place", "cave"), "REPORT ok", "You gain 5 experience.")
    out = find(c, "find.place", "cave")
    check("the same place again pays nothing", out, "ignored: already credited", absent=("You gain",))
    check("another place pays", find(c, "find.place", "tower"), "You gain 5 experience.")
    out = find(c, "find.plain", "cave")
    check("an event type without xp pays nothing", out, "REPORT ok", absent=("You gain",))
    c.command("reward 1100")
    t.quiet(c, 0.5)
    check("level 5: under the cap, the full amount", find(c, "find.place", "lake"), "You gain 100 experience.")
    out = find(c, "find.again", "x")
    check("xp with once=no is refused by the catalogue", out, "unknown event type", absent=("You gain",))
    check("and the catalogue says why", c.command("faults"), "cannot be used with once=no", "xp needs a whole number")

    print("--- the first make of a recipe")
    c.command("teach reed_mat")
    c.command("teach reed_flute")
    c.command("reeds")
    out = make(c, "reed mat")
    check("the first make pays", out, "You make", "You gain 25 experience.")
    out = make(c, "reed mat")
    check("the second does not", out, "You make", absent=("You gain",))
    check("a recipe of a rarer kind pays its own amount", make(c, "reed flute"), "You make", "You gain 60 experience.")
    c.command("quit", marker="Goodbye", timeout=5)

    late = login("anna")
    check("a character credited before the share was set is not paid afterwards", find(late, "find.place", "cave"), "already credited", absent=("You gain",))
    chief = login("dora")
    chief.command("promote " + h.SECRET)
    t.quiet(chief, 0.5)
    check("a wizard is paid nothing", find(chief, "find.place", "cave"), "wizards make no history", absent=("You gain",))
    chief.command("teach reed_mat")
    chief.command("reeds")
    check("a wizard who crafts is not told so", make(chief, "reed mat"), "You make", absent=("history", "You gain"))


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-dxp-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib, novice=True)
    for sub in ("domains/dxptest", "events", "crafting", "recipes", "world"):
        os.makedirs(os.path.join(mudlib, sub), exist_ok=True)
    for sub in ("crafting", "recipes"):   # a game's own data would name files and stations this test does not need
        for f in os.listdir(os.path.join(mudlib, sub)):
            os.remove(os.path.join(mudlib, sub, f))
    h.write(mudlib, D + "hall", HALL)
    for name in ("reed", "cord", "mat", "flute"):
        cap = name.capitalize()
        h.write(mudlib, D + name, ITEM % (cap, cap, name, name, name, name))
    common = "\nkind=Discovery\nchron=Discovery\ncategory=5"
    h.write(mudlib, "/events/find", group("Find", "id=find.place\ntitle=A place found" + common + "\nxp=100", "id=find.plain\ntitle=Seen" + common,
                                          "id=find.again\ntitle=Again" + common + "\nonce=no\nxp=10", "id=find.bad\ntitle=Bad" + common + "\nxp=lots"))
    h.write(mudlib, "/events/craft", group("Craft", "id=craft.first_make\ntitle=Made" + common + "\nxp=25", "id=craft.first_make_rare\ntitle=Made" + common + "\nxp=60"))
    h.write(mudlib, "/crafting/dxp_materials", CRAFT_DATA)
    h.write(mudlib, "/recipes/dxp", RECIPES)
    started = time.time()
    try:
        config(mudlib)
        session(work, mudlib, off)
        config(mudlib, "        DiscoveryXpShare = 0.05;")
        session(work, mudlib, on)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    print(f"\nwhole test {time.time() - started:.0f} s")
    print(f"{len(h.failures)} failure(s)")
    return 1 if h.failures else 0


if __name__ == "__main__":
    sys.exit(main())
