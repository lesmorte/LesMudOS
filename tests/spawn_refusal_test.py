#!/usr/bin/env python3
"""Tests for three small things a room or a creature may ask for: a spawn picked at random (Room.AddSpawnOneOf), a creature that cannot be attacked
for a time (Living.FightRefusal), and the natures `orc` and `elf`.

  1. AddSpawnOneOf: every path turns up and nothing else does, the count is kept, a path named twice comes about twice as often, the pick is made
     again when one is replaced, one that is still there is never changed, a corpse holds the place as for AddSpawn, one path alone works, `stat`
     names the paths, and a missing path or no path at all stops the room when it loads (not on the day it is picked).
  2. FightRefusal: `kill` and a skill aimed at the creature are refused in its own words, no fight starts and nothing is paid; a helper that would
     join against it stays out; in the dark "something" is never the one that refuses; it does not end a fight that is on; a creature that refuses
     may attack and is fought back; when it stops refusing it can be attacked; TakeDamage does not ask.
  3. The registry: `orc` and `elf` are natures, for creatures only, beside those there were.
  4. Lint: the paths of an AddSpawnOneOf are read as spawns (a shopkeeper in a dim room is found through either), and an orc draws nothing.

Usage (after `dotnet build`):   LESMUDOS_TEST_PORT=5083 python3 tests/spawn_refusal_test.py
"""
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "5083")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402

ROOT = h.ROOT
T = "/domains/spr/"
check = h.check
REFUSAL = "The guards stand between you and their chief."

PROBE = r'''// @inherit /std/thing
public class SprProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("spr", Do); }
    private List<ObjectRef> Creatures(ObjectRef room) => AllInventory(room).Where(o => o.IsAlive && o.Call<bool>("IsCreature") && !Interactive(o) && !o.Call<bool>("IsDead")).ToList();
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var room = Environment(me)!;
        ObjectRef? Find(string id) => id == "me" ? me : Creatures(room).FirstOrDefault(o => o.Call<bool>("Id", id));
        try
        {
            switch (w[0])
            {
                case "tele": MoveObject(me, LoadObject("/domains/spr/" + w[1])); Write("SPR tele\n"); return true;
                case "load": LoadObject("/domains/spr/" + w[1]); Write("SPR loaded\n"); return true;
                case "spawn": MoveObject(CloneObject("/domains/spr/" + w[1]), room); Write("SPR spawned\n"); return true;
                case "kinds": // kinds <room>: how many of each file
                {
                    var there = LoadObject("/domains/spr/" + w[1]);
                    Write("SPR " + string.Join(" ", Creatures(there).GroupBy(o => o.ProgramPath.Substring(o.ProgramPath.LastIndexOf('/') + 1)).OrderBy(g => g.Key).Select(g => g.Key + "=" + g.Count())) + " .\n");
                    return true;
                }
                case "rolls": // rolls <room> <n>: take the one creature away without a corpse and reset, n times
                {
                    var there = LoadObject("/domains/spr/" + w[1]);
                    var seen = "";
                    for (var i = 0; i < int.Parse(w[2]); i++)
                    {
                        foreach (var o in Creatures(there)) o.Call("WanderOff");
                        there.Call("Reset");
                        var now = Creatures(there);
                        seen += now.Count == 1 ? now[0].ProgramPath.Substring(now[0].ProgramPath.LastIndexOf('/') + 1)[0] : '?';
                    }
                    Write("SPR " + seen + "\n");
                    return true;
                }
                case "same": // same <room> <n>: reset n times; is it the same creature?
                {
                    var there = LoadObject("/domains/spr/" + w[1]);
                    var one = Creatures(there).Single();
                    for (var i = 0; i < int.Parse(w[2]); i++) there.Call("Reset");
                    var now = Creatures(there);
                    Write("SPR " + (now.Count == 1 && now[0] == one) + "\n");
                    return true;
                }
                case "die": Find(w[1])!.Call("Die", (ObjectRef?)null); Write("SPR died\n"); return true;
                case "reset": LoadObject("/domains/spr/" + w[1]).Call("Reset"); Write("SPR reset\n"); return true;
                case "hurt": Find(w[1])!.Call("TakeDamage", int.Parse(w[2]), (ObjectRef?)null); Write("SPR hurt\n"); return true;
                case "open": Find(w[1])!.Call("SetOpen", w[2] == "yes"); Write("SPR open\n"); return true;
                case "attack": Write("SPR " + Find(w[1])!.Call<bool>("GoFor", Find(w[2])) + "\n"); return true;
                case "state": { var o = Find(w[1])!; Write($"SPR vit={o.Call<int>("QueryVitality")} end={o.Call<int>("QueryEndurance")} fighting={o.Call<bool>("QueryInCombat")}\n"); return true; }
                case "with": Write("SPR " + Find(w[1])!.Call<bool>("QueryFightingWith", Find(w[2])) + "\n"); return true;
                case "family": Write("SPR " + LoadObject("/secure/tags").Call<string>("QueryFamilyOf", w[1]) + "\n"); return true;
                case "resolve": Write("SPR " + string.Join(",", LoadObject("/secure/tags").Call<List<string>>("QueryResolved", w[1].Split(',').ToList(), w[2]) ?? new()) + "\n"); return true;
            }
        }
        catch (MudRuntimeException e) { Write("SPR ERR " + e.Message.Replace("\n", " ") + "\n"); return true; }
        return false;
    }
}
'''

JAB = r'''// @inherit /std/skill
public class SprJabSkill : Skill
{
    public override void Create()
    {
        Title = "Test Jab"; Command = "sprjab"; Kind = "skill"; Summary = "A test-only attack."; Target = "enemy"; IsAttack = true; EnduranceCost = 5; Recovery = 0.5;
    }
}
'''


def creature(cls, ident, extra="", body="", tags="beast"):
    return f"""// @inherit /std/monster
public class {cls} : Monster
{{
    public override void Create()
    {{
        Name = "{ident.title()}"; Ids.Add("{ident}"); ShortDesc = "a {ident}"; LongDesc = "A creature made for the spawn and refusal test.";
        Tags.Add("{tags}"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite");
        Level = 1; MaxVitality = 5000; DamageMin = 1; DamageMax = 1; ToHit = -40; XpValue = 0; Aggressive = false; Assist = false; BaseReaction = 1.0; {extra}
    }}
{body}}}
"""


CHIEF = creature("SprChief", "chief", tags="orc", body=f'''
    private bool open;
    public void SetOpen(bool value) {{ open = value; }}
    public bool GoFor(ObjectRef target) => StartFight(target);
    private bool Guarded() => Environment() is {{ }} room && AllInventory(room).Any(o => o.IsAlive && o.Call<bool>("Id", "guard") && !o.Call<bool>("IsDead"));
    public override string? FightRefusal(ObjectRef attacker) => !open && Guarded() ? "{REFUSAL}" : null;
''')
HELPER = creature("SprHelper", "helper", body="    public bool GoFor(ObjectRef target) => StartFight(target);\n")


def files():
    def room(cls, short, body="", light=None):
        extra = f"        Light = {light}; DarkDesc = \"Something breathes.\";\n" if light is not None else ""
        src = a.room(cls, short, {"out": h.TOWN_SQUARE}, extra + body, reset=3000)
        init = a.HALL_INIT.replace("/domains/ranktest/probe", T + "probe")
        return src.replace("    }\n}\n", "    }\n" + init + "}\n", 1)

    three = f'"{T}ant", "{T}bee", "{T}cow"'
    coin = "GoldMin = 1; GoldMax = 1;"
    return {
        T + "probe": PROBE,
        "/skills/spr_jab": JAB,
        T + "ant": creature("SprAnt", "ant", coin), T + "bee": creature("SprBee", "bee", coin), T + "cow": creature("SprCow", "cow", coin),
        T + "chief": CHIEF, T + "guard": creature("SprGuard", "guard", tags="orc"), T + "helper": HELPER,
        T + "hall": room("SprHall", "Spawn Hall"),
        T + "many": room("SprMany", "Many Pen", f"        AddSpawnOneOf(90, {three});\n"),
        T + "weighted": room("SprWeighted", "Weighted Pen", f'        AddSpawnOneOf(200, "{T}ant", "{T}ant", "{T}bee");\n'),
        T + "one": room("SprOne", "One Pen", f"        AddSpawnOneOf(1, {three});\n"),
        T + "single": room("SprSingle", "Single Pen", f'        AddSpawnOneOf(2, "{T}ant");\n        AddSpawn("{T}bee");\n'),
        T + "missing": room("SprMissing", "Missing Pen", f'        AddSpawnOneOf(1, {", ".join([chr(34) + T + "ant" + chr(34)] * 30)}, "{T}nosuch");\n'),
        T + "none": room("SprNone", "None Pen", "        AddSpawnOneOf(1);\n"),
        T + "court": room("SprCourt", "The Court", f'        AddSpawn("{T}chief");\n        AddSpawn("{T}guard", 2);\n'),
        T + "dark": room("SprDark", "Dark Court", f'        AddSpawn("{T}chief");\n        AddSpawn("{T}guard");\n', light=-1),
    }


def spr(c, line):
    a.drain(c, 0.3)
    out = c.command("spr " + line)
    m = re.search(r"SPR (.*)", out)
    return m.group(1).strip() if m else out


def kinds(c, room):
    return {k: int(v) for k, v in re.findall(r"(\w+)=(\d+)", spr(c, "kinds " + room))}


def state(c, who):
    m = re.search(r"vit=(\d+) end=(\d+) fighting=(\w+)", spr(c, "state " + who))
    return {"vit": int(m.group(1)), "end": int(m.group(2)), "fighting": m.group(3) == "True"}


def step_spawns(w):
    print("\n=== AddSpawnOneOf")
    got = kinds(w, "many")
    check("ninety places are filled, with the named creatures and nothing else", f"{sum(got.values())} {sorted(got)}", "90 ['ant', 'bee', 'cow']")
    check("each of the three comes about as often (30 expected, at least 10)", str(min(got.values()) >= 10), "True")
    got = kinds(w, "weighted")
    check("a path named twice of three comes more often (133 and 67 expected)", f"{sum(got.values())} {got.get('ant', 0) > got.get('bee', 0) >= 30}", "200 True")
    seen = spr(w, "rolls one 60")
    check("the pick is made again each time one is replaced, always one at a time", f"{len(seen)} {sorted(set(seen))}", "60 ['a', 'b', 'c']")
    check("one that is still there is never changed for another", spr(w, "same one 30"), "True")
    w.command("spr tele one")
    a.drain(w, 0.3)
    who = next(iter(kinds(w, "one")))
    spr(w, "die " + who)
    spr(w, "reset one")
    check("its corpse holds the place, as for AddSpawn", str(kinds(w, "one")), "{}")
    check("... and lies there", w.command("look"), "corpse of")
    check("one path alone, beside an ordinary AddSpawn", str(kinds(w, "single")), "{'ant': 2, 'bee': 1}")
    check("stat names the paths of a random spawn", w.command("stat here"), f"Spawn one of {T}ant, {T}bee, {T}cow x1")
    w.command("spr tele single")
    check("... and an ordinary one reads as before", w.command("stat here"), f"Spawn {T}bee x1: 1 alive")
    out = spr(w, "load missing")
    check("a path that does not exist stops the room when it loads, though it is one in thirty-one", out, "ERR", absent=("loaded",))
    check("so does a list with nothing in it", spr(w, "load none"), "ERR", "at least one path")


def step_refusal(w, p):
    print("\n=== FightRefusal")
    p.command("spr tele court")
    w.command("spr tele court")
    a.drain(p, 0.4)
    before = state(p, "me")
    check("kill is refused in the creature's own words", p.command("kill chief"), REFUSAL, absent=("You attack",))
    check("a skill aimed at it is refused in the same words", p.command("sprjab chief"), REFUSAL, absent=("You attack",))
    time.sleep(0.5)
    after = state(p, "me")
    check("no fight has started", f"{after['fighting']} {state(p, 'chief')['fighting']}", "False False")
    check("and the skill cost nothing", str(after["end"] >= before["end"]), "True")
    spr(w, "spawn helper")
    check("another creature cannot start on it either", spr(w, "attack helper chief"), "False")
    out = p.command("kill guard")
    check("a guard can be attacked", out, "You attack")
    check("and the one that refuses has not joined in", spr(p, "with me chief"), "False")
    check("in the middle of a fight it still refuses", p.command("kill chief"), REFUSAL)
    spr(w, "die guard")
    check("while the second guard lives it refuses", p.command("kill chief"), REFUSAL)
    spr(w, "die guard")
    time.sleep(0.3)
    check("when no guard is left it can be attacked", p.command("kill chief"), "You attack")
    check("... and is fighting", spr(p, "with me chief"), "True")
    spr(w, "spawn guard")
    time.sleep(0.5)
    check("a guard who comes back does not end a fight that is on", spr(p, "with me chief") + " " + p.command("sprjab chief"), "True", absent=(REFUSAL,))
    v0 = state(p, "chief")["vit"]
    said = ""
    for _ in range(12):   # a blow every 6 seconds or so, and some miss: wait for one that lands
        said += a.quiet(p, 5.0)
        if state(p, "chief")["vit"] < v0:
            break
    check("the blows still land, guard or no guard", str(state(p, "chief")["vit"] < v0) + " " + said[-300:], "True")
    check("but someone who was not in it is refused", w.command("kill chief"), REFUSAL)
    for _ in range(12):
        out = p.command("flee")
        a.drain(p, 0.5)
        if "Town Square" in p.command("look"):
            break
        time.sleep(2.0)
    p.command("down")
    print("\n=== it attacks first; damage that is no fight")
    v0 = state(w, "chief")["vit"]
    spr(w, "hurt chief 7")
    check("TakeDamage does not ask", str(v0 - state(w, "chief")["vit"]), "7")
    check("a creature that refuses may attack", spr(w, "attack chief me"), "True")
    check("... and is an enemy like any: kill does not refuse", w.command("kill chief"), absent=(REFUSAL,))
    spr(w, "die chief")
    print("\n=== in the dark")
    p.command("spr tele dark")
    a.drain(p, 0.4)
    check("the room is dark", p.command("look"), "Something breathes.")
    check("something is the guard, not the one that refuses", p.command("kill something"), "You attack something")
    check("... the guard", spr(p, "with me guard") + " " + spr(p, "with me chief"), "True False")


def step_tags(w):
    print("\n=== orc and elf")
    for word in ("orc", "elf", "goblin", "beast", "human", "undead", "spirit", "plant", "construct"):
        check(f"`{word}` is a nature", spr(w, "family " + word), "nature")
    check("an orc resolves as a creature's nature", spr(w, "resolve orc,club creature"), "O:nature:orc")
    check("a weapon may not be an elf", spr(w, "resolve elf,melee weapon"), "!elf")


def step_lint():
    print("\n=== lint")
    work = tempfile.mkdtemp(prefix="lesmudos-sprlint-")
    try:
        def put(path, text):
            full = os.path.join(work, path + ".cs")
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, "w") as f:
                f.write(text)
        for name, cls in (("thing", "Thing : MudObject"), ("room", "Room : Thing"), ("monster", "Monster : Thing"), ("shopkeeper", "Shopkeeper : Thing")):
            put("std/" + name, ("" if name == "thing" else "// @inherit /std/thing\n") + f"public class {cls} {{ }}\n")
        os.makedirs(os.path.join(work, "secure"), exist_ok=True)
        for fn in ("tags", "blows"):
            shutil.copy(os.path.join(ROOT, "mudlib", "secure", fn + ".cs"), os.path.join(work, "secure", fn + ".cs"))
        put("domains/lint/seller", '// @inherit /std/shopkeeper\npublic class LSeller : Shopkeeper\n{\n    public override void Create() { Name = "Sal"; Ids.Add("sal"); ShortDesc = "Sal"; LongDesc = "A seller."; AddStock("/domains/lint/brute", 5); }\n}\n')
        put("domains/lint/brute", creature("LBrute", "brute", tags="orc"))
        for name, call in (("dima", 'AddSpawn("/domains/lint/seller");'), ("dimb", 'AddSpawnOneOf(1, "/domains/lint/brute", "/domains/lint/seller");'), ("dimc", 'AddSpawnOneOf(1, "/domains/lint/brute", "/domains/lint/nosuch");')):
            put("domains/lint/" + name, f'// @inherit /std/room\npublic class L{name.title()} : Room\n{{\n    public override void Create()\n    {{\n        ShortDesc = "Dim"; LongDesc = "A dim room."; Light = 0;\n        {call}\n    }}\n}}\n')
        out = subprocess.run([sys.executable, os.path.join(ROOT, "tests", "lint_area.py"), "--mudlib", work, "/domains/lint/"], capture_output=True, text=True).stdout
        lines = {n: "\n".join(l for l in out.splitlines() if f"/domains/lint/{n}:" in l) for n in ("dima", "dimb", "dimc", "brute")}
        shop = "a room with a shopkeeper is below Light 1"
        check("a shopkeeper in a dim room is found through AddSpawn", lines["dima"], shop)
        check("and through AddSpawnOneOf, wherever it is in the list", lines["dimb"], shop)
        check("a path of an AddSpawnOneOf that does not exist is an error", lines["dimc"], "ERROR", "/domains/lint/nosuch")
        check("an orc draws nothing", lines["brute"] or "nothing", "nothing")
    finally:
        shutil.rmtree(work, ignore_errors=True)


def login(name):
    c = h.Client(name)
    c.read_until("> ")
    c.command("down")
    a.drain(c, 0.4)
    return c


def main():
    step_lint()
    work = tempfile.mkdtemp(prefix="lesmudos-spr-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "spr"), exist_ok=True)
    for path, source in files().items():
        h.write(mudlib, path, source)
    calling = os.path.join(mudlib, "classes", "adventurer.cs")   # the calling the test client chooses, the demo's or a game's
    text = open(calling, encoding="utf-8").read()
    with open(calling, "w", encoding="utf-8") as f:
        f.write(text.replace("        ClassName = ", '        Skills.Add("spr_jab");\n        ClassName = ', 1))
    h.edit(mudlib, h.TOWN_SQUARE, 'Exits["north"]', f'Exits["down"] = "{T}hall";\n        Exits["north"]')
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        w = login("sprwiz")
        check("the secret makes the first wizard", w.command("promote " + h.SECRET), "level 10 wizard")
        p = login("sprone")
        step_spawns(w)
        step_refusal(w, p)
        step_tags(w)
        w.command("shutdown")
        time.sleep(1.5)
        log.flush()
        errors = [l for l in open(os.path.join(work, "driver.log")).read().splitlines() if "ERROR" in l and "/domains/spr/missing" not in l and "/domains/spr/none" not in l]
        check("the driver logged no errors (but for the two rooms meant to fail)", "\n".join(errors)[:800] or "ok", "ok")
    finally:
        proc.kill()
        log.close()
        if h.failures:
            print("\n--- driver log ---")
            print(open(os.path.join(work, "driver.log")).read()[-3000:])
        shutil.rmtree(work, ignore_errors=True)
    print(f"\nwhole test {time.time() - started:.0f} s")
    print(f"{len(h.failures)} failure(s)")
    return 1 if h.failures else 0


if __name__ == "__main__":
    sys.exit(main())
