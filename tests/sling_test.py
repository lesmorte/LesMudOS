#!/usr/bin/env python3
"""Tests for the `sling` kind: a ranged blunt attack (a stone from a sling) with its own ladder of hit words.

  1. The registry: `sling` is a word of the kind family, it implies ranged and blunt, there is still no ranged blunt ladder pair (a ranged blunt
     kind that is not natural still has no words), and `spit` and `bow` are as before.
  2. /secure/blows: the four tiers of the `sling` ladder, and that the ladder is chosen for a sling whatever reach and damage are given.
  3. Lint (checks 17 and 18): a creature whose attack is a sling passes check 17; a ranged blunt club still does not; a name word "sling" with
     another kind is an error; a description that names a sling needs a sling attack.
  4. Live: a creature with a sling attack hits a character, and the line is in the sling's words (pelts you hard), read by the target and by a bystander.

Usage (after `dotnet build`):   LESMUDOS_TEST_PORT=5082 python3 tests/sling_test.py
"""
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "5082")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402

ROOT = h.ROOT
T = "/domains/slt/"
check = h.check

PROBE = r'''// @inherit /std/thing
public class SltProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("scall", Do); AddAction("sspawn", Do); }
    private object? Arg(string a)
    {
        if (a.StartsWith("L:")) return a.Substring(2).Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (a == "_") return "";
        if (int.TryParse(a, out var n)) return n;
        return a;
    }
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (QueryVerb() == "sspawn") { MoveObject(CloneObject(w[0]), Environment(me)!); Write("SPAWNED\n"); return true; }
        try
        {
            var r = LoadObject(w[0]).Call(w[1], w.Skip(2).Select(Arg).ToArray());
            Write("CALL " + (r is List<string> l ? "[" + string.Join(",", l) + "]" : r?.ToString() ?? "null") + "\n");
        }
        catch (MudRuntimeException e) { Write("CALL ERR " + e.Message + "\n"); }
        return true;
    }
}
'''

SLINGER = r'''// @inherit /std/monster
public class SltSlinger : Monster
{
    public override void Create()
    {
        Name = "Slinger"; Ids.Add("slinger"); ShortDesc = "a slinger"; LongDesc = "A man with a sling and a pouch of round stones.";
        Tags.Add("human"); Tags.Add("ranged"); Tags.Add("blunt"); Tags.Add("sling");
        Level = 1; MaxVitality = 100000; DamageMin = 10; DamageMax = 10; ToHit = 100; XpValue = 0; Aggressive = true; BaseReaction = 1.0;
        AddCombatAction("sling", "Sling Stone", preparation: 0, recovery: 0.5, reach: "ranged", damage: "blunt", tagKind: "sling");
    }
}
'''


def call(c, *words):
    out = c.command("scall " + " ".join(words))
    m = re.search(r"CALL (.*)", out)
    return m.group(1).strip() if m else out


LINT_BASE = {"std/thing": "public class Thing : MudObject { }\n", "std/monster": "// @inherit /std/thing\npublic class Monster : Thing { }\n"}


def lint_creature(name, body, inherit="/std/monster"):
    return f"""// @inherit {inherit}
public class L{name.title()} : Monster
{{
    public override void Create()
    {{
        {body}
    }}
}}
"""


def step_lint():
    print("\n=== lint (checks 17 and 18)")
    work = tempfile.mkdtemp(prefix="lesmudos-slinglint-")
    try:
        for path, source in LINT_BASE.items():
            os.makedirs(os.path.join(work, os.path.dirname(path)), exist_ok=True)
            with open(os.path.join(work, path + ".cs"), "w") as f:
                f.write(source)
        os.makedirs(os.path.join(work, "secure"), exist_ok=True)
        for fn in ("tags", "blows"):
            shutil.copy(os.path.join(ROOT, "mudlib", "secure", fn + ".cs"), os.path.join(work, "secure", fn + ".cs"))
        cases = {
            "slinger": 'Name = "Slinger"; ShortDesc = "a slinger"; LongDesc = "A man with a sling."; Tags.Add("human"); Tags.Add("ranged"); Tags.Add("blunt"); Tags.Add("sling"); AddCombatAction("sling", "Sling Stone", preparation: 1, recovery: 1.5);',
            "rangedclub": 'Name = "Rangedclub"; Tags.Add("human"); Tags.Add("ranged"); Tags.Add("blunt"); Tags.Add("club");',
            "stonebow": 'Name = "Stonebow"; Tags.Add("human"); Tags.Add("melee"); Tags.Add("blunt"); Tags.Add("club"); AddCombatAction("s", "Sling Stone", preparation: 0, recovery: 1.0);',
            "slingless": 'Name = "Slingless"; LongDesc = "He twirls a sling."; Tags.Add("human"); Tags.Add("melee"); Tags.Add("blunt"); Tags.Add("club"); AddCombatAction("h", "Club Blow", preparation: 0, recovery: 1.0);',
        }
        for name, body in cases.items():
            full = os.path.join(work, "domains", "lint", name + ".cs")
            os.makedirs(os.path.dirname(full), exist_ok=True)
            with open(full, "w") as f:
                f.write(lint_creature(name, body))
        out = subprocess.run([sys.executable, os.path.join(ROOT, "tests", "lint_area.py"), "--mudlib", work, "/domains/lint/"], capture_output=True, text=True).stdout
        lines = {n: [l for l in out.splitlines() if f"/domains/lint/{n}:" in l] for n in cases}
        check("lint: a creature whose attack is a sling draws nothing", str(lines["slinger"]), "[]")
        check("lint: a ranged blunt club has no ladder", "\n".join(lines["rangedclub"]), "no hit-wording ladder for (ranged, blunt)")
        check("lint: an action called Sling Stone that is a club", "\n".join(lines["stonebow"]), "action 'Sling Stone' says 'sling' (sling) but its kind is 'club'")
        check("lint: a description that names a sling with no sling attack (a warning)", "\n".join(lines["slingless"]), "the description names a sling but no attack of the creature is of kind 'sling'")
    finally:
        shutil.rmtree(work, ignore_errors=True)


def run(work):
    w = h.Client("slwiz")
    w.read_until("> ")
    check("the secret makes the first wizard", w.command("promote " + h.SECRET), "level 10 wizard")
    a.drain(w, 0.4)
    w.command("down")
    a.drain(w, 0.4)
    print("\n=== registry")
    check("`sling` is a kind", call(w, "/secure/tags", "QueryFamilyOf", "sling"), "kind")
    check("a sling implies ranged and blunt", call(w, "/secure/tags", "QueryImplied", "sling"), "ranged blunt")
    check("and it is active, not reserved", call(w, "/secure/tags", "QueryIsActive", "sling"), "True")
    check("spit and bow are as before", call(w, "/secure/tags", "QueryImplied", "spit") + " | " + call(w, "/secure/tags", "QueryImplied", "bow"), "ranged blunt | ranged piercing")
    check("there is still no ranged blunt ladder pair (only natural kinds have words there)", call(w, "/secure/tags", "QueryHasLadder", "ranged", "blunt"), "False")
    out = call(w, "/secure/tags", "QueryResolved", "L:sling,human", "creature")
    check("resolved: a sling implies its reach and damage", out, "E:reach:ranged", "E:damage:blunt", "E:kind:sling")
    check("a weapon may not have the creature-only kind", call(w, "/secure/tags", "QueryResolved", "L:sling,ranged", "weapon"), "!sling")
    print("\n=== /secure/blows")
    for tier, want in enumerate(("graze|grazes|", "pelt|pelts|", "pelt|pelts| hard", "batter|batters| brutally")):
        check(f"the sling ladder, tier {tier}", call(w, "/secure/blows", "QueryWords", "sling", str(tier)), want)
    for r, d in (("ranged", "blunt"), ("_", "_"), ("melee", "slashing")):
        check(f"a sling kind takes its own ladder whatever the reach and damage ({r}/{d})", call(w, "/secure/blows", "QueryLadder", "sling", r, d), "sling")
    check("ranged piercing is still archery", call(w, "/secure/blows", "QueryLadder", "bow", "ranged", "piercing"), "archery")
    check("a spit is still a spit", call(w, "/secure/blows", "QueryLadder", "spit", "ranged", "blunt"), "spit")
    step_lint()
    print("\n=== live")
    victim = h.Client("slvic")
    victim.read_until("> ")
    victim.command("down")
    a.drain(victim, 0.3)
    a.drain(w, 0.3)
    w.command("sspawn " + T + "slinger")
    mine = a.quiet(w, 5.0)
    seen = a.quiet(victim, 1.0)
    m = re.search(r"A slinger (\w+) you( [^.\n]*)?\.", mine)
    check("a slinger's stone is told to its target in its words (grazes/pelts/batters, never 'hits' or 'shoots')", "ok" if m and m.group(1) in ("grazes", "pelts", "batters") else mine[-300:], "ok")
    check("the damage is 10 of the wizard's 30 Vitality: tier 2 reads 'pelts you hard'", mine, "pelts you hard")
    check("a bystander reads the same ladder in the third person", seen + "", "pelts Slwiz hard")
    return w


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-sling-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "slt"), exist_ok=True)
    h.write(mudlib, T + "probe", PROBE)
    h.write(mudlib, T + "slinger", SLINGER)
    init = a.HALL_INIT.replace("/domains/ranktest/probe", T + "probe")
    h.write(mudlib, T + "hall", a.room("SltHall", "The Sling Hall", {"out": h.TOWN_SQUARE}, reset=3000).replace("    }\n}\n", "    }\n" + init + "}\n", 1))
    h.edit(mudlib, h.TOWN_SQUARE, 'Exits["north"]', f'Exits["down"] = "{T}hall";\n        Exits["north"]')
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        w = run(work)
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
            print(open(os.path.join(work, "driver.log")).read()[-3000:])
        shutil.rmtree(work, ignore_errors=True)
    print(f"\nwhole test {time.time() - started:.0f} s")
    print(f"{len(h.failures)} failure(s)")
    return 1 if h.failures else 0


if __name__ == "__main__":
    sys.exit(main())
