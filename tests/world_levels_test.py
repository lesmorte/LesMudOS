#!/usr/bin/env python3
"""A world's own experience table and level-up heal (/std/world: XpTable, XpTableVersion, PreviousXpTable, XpRescaleText, LevelHeal;
docs/GAMES.md, "A world's own levels").

Starts the driver three times on one temporary copy of the mudlib, each time with a different /world/config, over the same saved characters:
  1. a world that sets nothing (today's table and the full heal): the engine's behaviour is unchanged, and four characters are made and
     edited on disk (a level 5, a level 4, a level 7, and one saved before table versions existed);
  2. a world with its own table, version 2 and the table it replaced: the one rescale at login (the numbers of the worked example), not
     twice, not for a level 7, not for a character made under the new version; the world's table is the one that levels people;
  3. the same with LevelHeal = "next_half": Vitality below, at and above half the new maximum, and two levels in one award.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4871 python3 tests/world_levels_test.py
"""
import glob
import json
import os
import re
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4871")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check
D = "/domains/levtest/"
OLD = [100, 300, 600, 1000, 5400, 12000, 21700, 34100, 49300]
NEW = [200, 600, 1300, 2400, 5400, 12000, 21700, 34100, 49300]

HALL = """// @inherit /std/room
public class LevtestHall : Room
{
    public override void Create()
    {
        ShortDesc = "The Level Hall";
        LongDesc = "A room made for the world levels test.";
        ResetSeconds = 3000;
    }
    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        // reward N: experience, as a kill would give it. setvit N: put Vitality at exactly N.
        AddAction("reward", a => { who.Call("AddXp", int.Parse(a.Trim())); return true; });
        AddAction("setvit", a =>
        {
            var want = int.Parse(a.Trim());
            var now = who.Call<int>("QueryVitality");
            if (now > want) who.Call("TakeDamage", now - want, null); else who.Call("Heal", want - now);
            return true;
        });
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


def table(numbers):
    return "new int[] { " + ", ".join(str(n) for n in numbers) + " }"


def saved(work, name):
    for f in glob.glob(os.path.join(work, "save", "**", "*.json"), recursive=True):
        if os.path.basename(f).lower() == name + ".json":
            return f
    raise AssertionError("no save file for " + name)


def edit_save(work, name, **fields):
    f = saved(work, name)
    data = json.load(open(f))
    for k, v in fields.items():
        if v is None:
            data.pop(k, None)
        else:
            data[k] = v
    json.dump(data, open(f, "w"), indent=2)


def read_save(work, name):
    return json.load(open(saved(work, name)))


class Run:
    def __init__(self, work, mudlib):
        self.work, self.mudlib = work, mudlib
        self.proc, self.log = t.start_driver(work, mudlib)
        self.clients = []

    def login(self, name):
        c = h.Client(name)
        text = c.read_until("> ")
        self.clients.append(c)
        return c, text

    def stop(self):
        for c in self.clients:
            try:
                c.command("quit", marker="Goodbye", timeout=5)
            except Exception:
                pass
        self.clients = []
        time.sleep(1.0)
        self.log.flush()
        self.proc.terminate()
        try:
            self.proc.wait(timeout=15)
        except Exception:
            self.proc.kill()
        self.log.close()


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-levels-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib, novice=True)
    os.makedirs(os.path.join(mudlib, "domains", "levtest"), exist_ok=True)
    h.write(mudlib, D + "hall", HALL)

    # ======================================================================== 1. a world that sets nothing
    config(mudlib)
    run = Run(work, mudlib)
    try:
        dana, text = run.login("dana")
        dana.command("setvit 3")
        out = dana.command("reward 99")
        check("default: 99 experience is not level 2 (the engine's table)", out, "You gain 99 experience.", absent=("reached level",))
        out = dana.command("reward 1")
        check("default: 100 is level 2, fully healed", out, "You have reached level 2!", "fully healed", absent=("wounds trouble",))
        s = t.score_of(dana)
        check("default: Vitality is the maximum after the level", f"{s['hp']}/{s['max']}", f"{s['max']}/{s['max']}")
        for name in ("alice", "bob", "carl", "eli"):
            run.login(name)
    finally:
        run.stop()
    check("default: no error logged", "ok" if not [l for l in open(os.path.join(work, "driver.log")) if " ERROR " in l] else "errors", "ok")
    # Characters as the first world left them, edited on disk: level and experience, and the version each was reckoned under.
    edit_save(work, "alice", Level=5, xp=1134, xpTableVersion=1)
    edit_save(work, "bob", Level=4, xp=934, xpTableVersion=1)
    edit_save(work, "carl", Level=7, xp=12500, xpTableVersion=1)
    edit_save(work, "eli", Level=5, xp=1134, xpTableVersion=None)  # saved before versions existed

    # ======================================================================== 2. the world's own table, version 2
    config(mudlib, f"        XpTable = {table(NEW)}; XpTableVersion = 2; PreviousXpTable = {table(OLD)};")
    run = Run(work, mudlib)
    try:
        alice, text = run.login("alice")
        check("rescale: Alice is told one line", text, "The reckoning of experience has changed; you stand where you stood.")
        s = t.score_of(alice)
        check("rescale: level 5 with 1,134 keeps level 5", str(s["level"]), "5")
        check("rescale: and has 2,491 experience", str(s["xp"]), "2491")
        bob, text = run.login("bob")
        s = t.score_of(bob)
        check("rescale: level 4 with 934 keeps level 4 and has 2,219", f"{s['level']} {s['xp']}", "4 2219")
        check("rescale: Bob is told too", text, "you stand where you stood")
        carl, text = run.login("carl")
        s = t.score_of(carl)
        check("rescale: a level 7 character is unchanged", f"{s['level']} {s['xp']}", "7 12500", absent=())
        check("rescale: and is told nothing", "stand where" in text and "told" or "silent", "silent")
        eli, text = run.login("eli")
        s = t.score_of(eli)
        check("rescale: a character saved before versions existed is rescaled too", f"{s['level']} {s['xp']}", "5 2491")
        check("rescale: the saved version is now the world's", str(read_save(work, "alice").get("xpTableVersion")), "2")
        check("table: the next level for Alice is the world's 5,400", alice.command("xp"), "5400")
        # the world's table levels people
        newbie, text = run.login("newbie")
        check("new: a character made under the new version is not told of a rescale", "stand where" in text and "told" or "silent", "silent")
        check("new: and is marked with the world's version", str(read_save(work, "newbie").get("xpTableVersion")), "2")
        out = newbie.command("reward 150")
        check("table: 150 experience is not level 2 on the world's table", out, "You gain 150 experience.", absent=("reached level",))
        out = newbie.command("reward 150")
        check("table: 300 is level 2 (the table says 200)", out, "You have reached level 2!")
        s = t.score_of(newbie)
        check("new: Newbie has 300 experience", f"{s['level']} {s['xp']}", "2 300")
        out = newbie.command("reward 300")
        check("table: 600 is level 3 and no more", out, "You have reached level 3!", absent=("level 4",))
    finally:
        run.stop()
    check("rescale: no error logged", "ok" if not [l for l in open(os.path.join(work, "driver.log")) if " ERROR " in l] else "errors", "ok")
    # Not twice: the same world again, then a world that only changes the heal.
    config(mudlib, f"        XpTable = {table(NEW)}; XpTableVersion = 2; PreviousXpTable = {table(OLD)}; LevelHeal = \"next_half\";")
    run = Run(work, mudlib)
    try:
        alice, text = run.login("alice")
        s = t.score_of(alice)
        check("not twice: Alice logs in again with 2,491 and no word", f"{s['level']} {s['xp']}", "5 2491", absent=())
        check("not twice: nothing is told", "stand where" in text and "told" or "silent", "silent")
        newbie, text = run.login("newbie")
        s = t.score_of(newbie)
        check("not twice: Newbie keeps 600", f"{s['level']} {s['xp']}", "3 600")

        # ================================================================ 3. next_half
        hero, _ = run.login("hero")
        out = hero.command("reward 200")
        check("next_half: the message", out, "You have reached level 2!", "You feel stronger, and your wounds trouble you less.", absent=("fully healed",))
        m2 = t.number(r"level 2! .*?Maximum Vitality is now (\d+)", out.replace("\n", " "))
        check("next_half: the maximum at level 2 is read", str(m2 is not None), "True")
        s = t.score_of(hero)
        check("next_half: a full character stays full", f"{s['hp']}", str(s["max"]))
        half = (m2 + 1) // 2
        cases = (("49 percent", half - 1 if m2 % 2 == 0 else half - 1), ("exactly 50 percent", half), ("51 percent", half + 1))
        if m2 % 2:
            cases = (("just below half", half - 1), ("at half rounded up", half), ("just above half", half + 1))
        for i, (label, vit) in enumerate(cases):
            name = "half" + "abc"[i]
            c, _ = run.login(name)
            c.command(f"setvit {vit}")
            check(f"next_half: {label}: set to {vit} of {m2}", str(t.score_of(c)["hp"]), str(vit))
            out = c.command("reward 200")
            s = t.score_of(c)
            if vit * 2 < m2:
                check(f"next_half: {label} (below half) becomes half rounded up", f"{s['hp']}/{s['max']}", f"{half}/{m2}")
            else:
                check(f"next_half: {label} (at or above half) becomes the maximum", f"{s['hp']}/{s['max']}", f"{m2}/{m2}")
        check("next_half: the below-half case is really below", str(cases[0][1] * 2 < m2), "True")
        check("next_half: the at-half case is really not below", str(cases[1][1] * 2 < m2), "False")
        # two levels in one award: once, after the last level
        two, _ = run.login("two")
        two.command(f"setvit {half}")  # exactly half of the level 2 maximum
        out = two.command("reward 600")
        flat = out.replace("\n", " ")
        check("two levels: both are announced", out, "You have reached level 2!", "You have reached level 3!")
        m3 = t.number(r"level 3! .*?Maximum Vitality is now (\d+)", flat)
        s = t.score_of(two)
        expect = (m3 + 1) // 2 if half * 2 < m3 else m3
        check(f"two levels: one heal at the end ({half} of {m3} is below half: {expect}), not one per level", f"{s['hp']}/{s['max']}", f"{expect}/{m3}")
        check("two levels: the case would differ per level", str(expect != m3), "True")
    finally:
        run.stop()
    check("next_half: no error logged", "ok" if not [l for l in open(os.path.join(work, "driver.log")) if " ERROR " in l] else "errors", "ok")

    if h.failures:
        print(f"\n{len(h.failures)} check(s) failed: {', '.join(h.failures)}\nWork directory kept: {work}")
        sys.exit(1)
    shutil.rmtree(work, ignore_errors=True)
    print("\nAll world level checks passed.")


if __name__ == "__main__":
    main()
