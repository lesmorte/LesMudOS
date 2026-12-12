#!/usr/bin/env python3
"""Tests for spawn generators and waking and sleeping (stage 2 of the wandering spec).

  1. A generator listed by its area fills its population when a player first walks into its range, one creature at a time, never in the
     room the player has just entered and never in a room with a player; `max` holds for a kind.
  2. The number is kept and never passed: a killed creature is replaced RespawnSeconds later, not while its corpse lies anywhere.
  3. A creature file that does not load stops only its own kind; the rest are made.
  4. Asleep, nothing is made; after a long sleep the wanderers are scattered and what fell due is made.
  5. A fast generator (under 300 s) makes creatures that carry no summons; a slow one does not.
  6. The questions (QueryAlive, QueryWhere, QueryState), the made/killed counts, and `population` with its level-10 subcommands
     (fill, clear, wake, sleep), refused below level 10.
  7. Lint: a generator whose range or creature does not exist, a SpawnIn room outside its range or Safe, a generator no area lists, a boss
     that wanders; the supply line.

Usage (after `dotnet build`):   LESMUDOS_TEST_PORT=5094 python3 tests/generator_test.py
"""
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "5094")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402
import wander_test as wt  # noqa: E402

T = "/domains/gt/"
check = h.check
POP = "/secure/population"

PROBE = wt.PROBE.replace("WtProbe", "GtProbe").replace('"/domains/wt/"', '"/domains/gt/"').replace(
    '{ "hall", "f1", "f2", "f3", "f4", "fd", "f5", "f6", "f7", "f8", "f9", "o1", "p1", "p2", "p3", "l1", "l2" }',
    '{ "hall", "w1", "w2", "w3", "w4", "w5", "c1" }')

AREA = r'''// @inherit /std/area
public class GtArea : Area
{
    public override void Create()
    {
        AreaName = "The Generator Wood";
        RegionName = "Testshire";
        DefineRange("wood", "/domains/gt/w*", except: new[] { "/domains/gt/w5" });
        DefineRange("copse", "/domains/gt/c1");
        Generators.Add("/domains/gt/gen/rabbits");
        Generators.Add("/domains/gt/gen/foxes");
        Generators.Add("/domains/gt/gen/broken");
    }
}
'''

RABBITS = r'''// @inherit /std/generator
public class GtRabbits : Generator
{
    public override void Create()
    {
        Range = "wood";
        Population = 4;
        RespawnSeconds = 40;
        Make("/domains/gt/mob/rabbit", weight: 3);
        Make("/domains/gt/mob/buck", weight: 3, max: 1);
        SpawnIn("/domains/gt/w1", "/domains/gt/w2", "/domains/gt/w3", "/domains/gt/w4");
        Wander(10, 20);
    }
}
'''

FOXES = r'''// @inherit /std/generator
public class GtFoxes : Generator
{
    public override void Create()
    {
        Range = "copse";
        Population = 1;
        RespawnSeconds = 600;
        Make("/domains/gt/mob/fox");
        Wander(0, 0);
    }
}
'''

BROKEN = r'''// @inherit /std/generator
public class GtBroken : Generator
{
    public override void Create()
    {
        Range = "copse";
        Population = 2;
        RespawnSeconds = 600;
        Make("/domains/gt/mob/nosuch", weight: 1);
        Make("/domains/gt/mob/fox", weight: 1);
    }
}
'''


def beast(cls, name, short):
    return f'''// @inherit /std/monster
public class {cls} : Monster
{{
    public override void Create()
    {{
        Name = "{name}"; Ids.Add("{name.lower()}"); ShortDesc = "{short}"; LongDesc = "A creature of the generator wood.";
        Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite");
        Level = 1; MaxVitality = 3; DamageMin = 0; DamageMax = 0; ToHit = -100; XpValue = 1;
        AddCombatAction("bite", "Bite", preparation: 0, recovery: 5.0);
    }}
}}
'''


def files():
    f = {T + "probe": PROBE, T + "area": AREA, T + "gen/rabbits": RABBITS, T + "gen/foxes": FOXES, T + "gen/broken": BROKEN,
         T + "mob/rabbit": beast("GtRabbit", "Rabbit", "a wood rabbit"), T + "mob/buck": beast("GtBuck", "Buck", "a big buck rabbit"),
         T + "mob/fox": beast("GtFox", "Fox", "a red fox")}
    init = a.HALL_INIT.replace("/domains/ranktest/probe", T + "probe")
    f[T + "hall"] = wt.wroom("GtHall", "The Generator Hall", {"out": h.TOWN_SQUARE, "wood": T + "w1", "copse": T + "c1"}, extra=init)
    f[T + "w1"] = wt.wroom("GtW1", "Wood One", {"east": T + "w2", "hall": T + "hall"})
    f[T + "w2"] = wt.wroom("GtW2", "Wood Two", {"west": T + "w1", "east": T + "w3"})
    f[T + "w3"] = wt.wroom("GtW3", "Wood Three", {"west": T + "w2", "east": T + "w4"})
    f[T + "w4"] = wt.wroom("GtW4", "Wood Four", {"west": T + "w3", "east": T + "w5"})
    f[T + "w5"] = wt.wroom("GtW5", "Wood Shelter", {"west": T + "w4"}, safe=True)
    f[T + "c1"] = wt.wroom("GtC1", "Copse", {"hall": T + "hall"})
    return f


W = wt.W


def where(c, *paths):
    return wt.where(c, *paths)


def state(c, gen):
    text = W(c, f"wcall {POP} QueryState {T}gen/{gen}")
    return dict(p.split("=", 1) for p in text.strip("{}").split(",") if "=" in p)


def run():
    w = h.Client("gtwiz")
    w.read_until("> ")
    check("the secret makes the first wizard", w.command("promote " + h.SECRET), "level 10 wizard")
    a.drain(w, 0.4)
    w.command("down")
    a.drain(w, 0.4)
    check("the register's times shortened for the test", W(w, "wtimes 5 3 6 10"), "True")

    print("\n=== filling")
    check("before anyone walks in, the generator is not even known", W(w, f"wcall {POP} QueryAlive {T}gen/rabbits"), "0")
    w.command("wood")
    a.drain(w, 0.3)
    seen_rooms, per_beat = [], []
    for _ in range(40):
        time.sleep(0.3)
        seen_rooms.append(where(w, T + "mob/rabbit", T + "mob/buck"))
        per_beat.append(int(re.search(r"made=(\d+)", W(w, f"wcall {POP} QueryClock")).group(1)))
        if len(seen_rooms[-1]) >= 4:
            break
    final = seen_rooms[-1]
    check("the wood fills to its population of four", str(len(final)), "4")
    check("one creature a beat (the register's count for the last beat is never above one)", str(max(per_beat)), "1")
    check("never in the room the player has just entered (w1)", ",".join(r for rooms in seen_rooms[:3] for r in rooms if r == "w1") or "none", "none")
    check("the buck's max of one holds", str(len(where(w, T + "mob/buck")) <= 1), "True")
    st = state(w, "rabbits")
    check("its state: awake, four alive of four, four made", f"{st.get('state')} {st.get('alive')}/{st.get('of')} made {st.get('made')}", "awake 4/4 made 4")
    rooms = W(w, f"wcall {POP} QueryWhere {T}gen/rabbits")
    check("QueryWhere lists the rooms", rooms, "/domains/gt/w")

    print("\n=== keeping the number")
    victim_room = where(w, T + "mob/rabbit")[0]
    w.command("goto " + T + victim_room)
    a.drain(w, 0.3)
    w.command("slay rabbit")
    a.drain(w, 0.5)
    st = state(w, "rabbits")
    check("a kill: three alive, one due, and the corpse holds its place", f"{st.get('alive')} {st.get('due')} {st.get('corpses')}", "3 1 1")
    check("the kill is counted (a wizard is a player)", st.get("killed", ""), "1")
    time.sleep(4.0)
    check("nothing is made while the corpse lies there", state(w, "rabbits").get("alive"), "3")
    W(w, "wrot")
    time.sleep(2.5)
    w.command("population fill rabbits")
    a.drain(w, 0.5)
    for _ in range(20):
        time.sleep(0.3)
        if state(w, "rabbits").get("alive") == "4":
            break
    check("`population fill` makes what is due now: back to four", state(w, "rabbits").get("alive"), "4")
    check("and never above it", str(len(where(w, T + "mob/rabbit", T + "mob/buck"))), "4")

    print("\n=== a broken kind, and a still generator")
    w.command("goto " + T + "c1")
    a.drain(w, 0.3)
    w.command("hall")  # the copse is one room: nothing appears in front of a player, so step out while it lingers awake
    time.sleep(2.0)
    check("a creature file that does not load stops only itself: the broken generator still makes foxes", state(w, "broken").get("alive"), "2")
    check("the still generator's fox is made too", state(w, "foxes").get("alive"), "1")

    print("\n=== summons")
    check("a fast generator (40 s) makes creatures that carry no summons", W(w, f"wfirst {T}mob/rabbit QueryNoSummons"), "True")
    check("a slow one (600 s) does not", W(w, f"wfirst {T}mob/fox QueryNoSummons"), "False")

    print("\n=== sleep")
    w.command("goto " + h.TOWN_SQUARE)
    time.sleep(5.0)
    check("with nobody there the wood sleeps", state(w, "rabbits").get("state"), "asleep")
    check("and the clock stops", W(w, f"wcall {POP} QueryClock"), "running=False")
    before = sorted(where(w, T + "mob/rabbit", T + "mob/buck"))
    time.sleep(7.0)
    check("asleep, nothing moves", str(sorted(where(w, T + "mob/rabbit", T + "mob/buck")) == before), "True")
    w.command("goto " + T + "w1")
    a.drain(w, 0.3)
    time.sleep(2.0)
    check("walking in wakes it", state(w, "rabbits").get("state"), "awake")

    print("\n=== the command")
    text = w.command("population")
    check("`population` shows the range, its generators and their numbers", text, "/domains/gt:wood", "gen/rabbits", "awake")
    text = w.command("population rabbit")
    check("`population TEXT` narrows it and lists the rooms", text, "gen/rabbits", "/domains/gt/w", absent=("gen/foxes",))
    check("`population clear` removes its creatures quietly", w.command("population clear rabbits"), "removed")
    check("cleared: none alive", state(w, "rabbits").get("alive"), "0")
    check("`population sleep`", w.command("population sleep rabbits"), "population sleep")
    ann = h.Client("gtann")
    ann.read_until("> ")
    check("a player has no population command", ann.command("population"), "What?")
    return w


LINT_GEN = '''// @inherit /std/generator
public class L{cls} : Generator
{{
    public override void Create() {{ {body} }}
}}
'''


def step_lint():
    print("\n=== lint")
    work = tempfile.mkdtemp(prefix="lesmudos-genlint-")
    try:
        base = {"std/thing": "public class Thing : MudObject { }\n", "std/monster": "// @inherit /std/thing\npublic class Monster : Thing { }\n",
                "std/room": "// @inherit /std/thing\npublic class Room : Thing { }\n",
                "std/generator": "public abstract class Generator : MudObject { }\n", "std/area": "public abstract class Area : MudObject { }\n"}
        for path, src in base.items():
            os.makedirs(os.path.join(work, os.path.dirname(path)), exist_ok=True)
            open(os.path.join(work, path + ".cs"), "w").write(src)
        os.makedirs(os.path.join(work, "secure"), exist_ok=True)
        for fn in ("tags", "blows"):
            shutil.copy(os.path.join(h.ROOT, "mudlib", "secure", fn + ".cs"), os.path.join(work, "secure", fn + ".cs"))
        d = os.path.join(work, "domains", "lg")
        os.makedirs(os.path.join(d, "gen"))
        open(os.path.join(d, "area.cs"), "w").write('// @inherit /std/area\npublic class LgArea : Area { public override void Create() { AreaName = "L"; DefineRange("wood", "/domains/lg/r*"); '
                                                   'Generators.Add("/domains/lg/gen/good"); Generators.Add("/domains/lg/gen/norange"); Generators.Add("/domains/lg/gen/nofile"); Generators.Add("/domains/lg/gen/outside"); Generators.Add("/domains/lg/gen/bossy"); } }\n')
        for room, safe in (("r1", False), ("r2", True), ("x1", False)):
            open(os.path.join(d, room + ".cs"), "w").write(f'// @inherit /std/room\npublic class Lg{room.upper()} : Room {{ public override void Create() {{ ShortDesc = "R"; LongDesc = "A room."; Safe = {str(safe).lower()}; }} }}\n')
        open(os.path.join(d, "mob.cs"), "w").write('// @inherit /std/monster\npublic class LgMob : Monster { public override void Create() { Name = "Mob"; Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite"); XpValue = 10; GoldMax = 4; } }\n')
        open(os.path.join(d, "boss.cs"), "w").write('// @inherit /std/monster\npublic class LgBoss : Monster { public override void Create() { Name = "Boss"; Boss = true; Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite"); } }\n')
        gens = {
            "good": 'Range = "wood"; Population = 6; RespawnSeconds = 600; Make("/domains/lg/mob"); SpawnIn("/domains/lg/r1"); Wander(60, 120);',
            "norange": 'Range = "moor"; Population = 2; Make("/domains/lg/mob"); SpawnIn("/domains/lg/r1");',
            "nofile": 'Range = "wood"; Population = 2; Make("/domains/lg/ghost"); SpawnIn("/domains/lg/r1");',
            "outside": 'Range = "wood"; Population = 2; Make("/domains/lg/mob"); SpawnIn("/domains/lg/x1", "/domains/lg/r2");',
            "bossy": 'Range = "wood"; Population = 1; Make("/domains/lg/boss"); SpawnIn("/domains/lg/r1"); Wander(30, 60);',
            "orphan": 'Range = "wood"; Population = 99; RespawnSeconds = 5; Make("/domains/lg/mob"); SpawnIn("/domains/lg/r1");',
        }
        for name, body in gens.items():
            open(os.path.join(d, "gen", name + ".cs"), "w").write(LINT_GEN.format(cls=name.title(), body=body))
        out = subprocess.run([sys.executable, os.path.join(h.ROOT, "tests", "lint_area.py"), "--mudlib", work, "/domains/lg/"], capture_output=True, text=True).stdout
        lines = lambda n: "\n".join(l for l in out.splitlines() if f"/domains/lg/gen/{n}:" in l)
        check("lint: a good generator draws no error", lines("good"), "", absent=("ERROR",))
        check("lint: and its supply line is printed", lines("good"), "supply")
        check("lint: a range that is not defined", lines("norange"), "range 'moor' is not defined")
        check("lint: a creature that does not exist", lines("nofile"), "/domains/lg/ghost does not exist")
        check("lint: a SpawnIn room outside the range, and a Safe one", lines("outside"), "outside its range", "is Safe")
        check("lint: a boss that wanders", lines("bossy"), "a boss that wanders")
        check("lint: a generator no area lists", lines("orphan"), "no area.cs lists it")
        check("lint: numbers outside their limits", lines("orphan"), "Population 99", "RespawnSeconds 5")
    finally:
        shutil.rmtree(work, ignore_errors=True)


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-gen-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "gt", "mob"), exist_ok=True)
    os.makedirs(os.path.join(mudlib, "domains", "gt", "gen"), exist_ok=True)
    for path, src in files().items():
        h.write(mudlib, path, src)
    h.edit(mudlib, h.TOWN_SQUARE, 'Exits["north"]', f'Exits["down"] = "{T}hall";\n        Exits["north"]')
    step_lint()
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        w = run()
        w.command("shutdown")
        time.sleep(1.5)
        log.flush()
        logged = open(os.path.join(work, "driver.log")).read()
        check("the broken kind was logged once", str(logged.count("nosuch does not load")), "1")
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
