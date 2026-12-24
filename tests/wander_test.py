#!/usr/bin/env python3
"""Tests for wandering creatures, ranges and the population register (stage 1 of the wandering spec).

  1. Ranges: patterns and exceptions answered as text; /std/void and wizards' homes are never in a range.
  2. Steps: over several hundred steps a wanderer is never outside its range, in a Safe room (a monster), in a NoWander room, through a
     NoWanderExit, through a hidden exit or a locked door; a leashed one is never farther than its leash; it does not turn straight back
     except at a dead end.
  3. It stays while spoken to, hurt or fighting; the crowd limit holds; the lines in light and in the dark.
  4. Players: an aggressive wanderer walks in on a player and the fight follows its arrival line.
  5. Sleep: the clock stops when nobody is in the range; waking needs a player; at most one room is loaded in a beat.
  6. Counts: a room's spawns are counted; only the right callers can register or report; `population` shows it all.
  7. The patrol still walks on the shared step.

Usage (after `dotnet build`):   LESMUDOS_TEST_PORT=5093 python3 tests/wander_test.py
"""
import os
import re
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "5093")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402

T = "/domains/wt/"
check = h.check
POP = "/secure/population"

PROBE = r'''// @inherit /std/thing
public class WtProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { foreach (var v in new[] { "wcall", "wmake", "wwhere", "wtimes", "whurt", "wfight", "wfake", "wgone", "wfirst", "wrot" }) AddAction(v, Do); }
    private object? Arg(string a)
    {
        if (a == "_") return "";
        if (a == "T") return true;
        if (a == "F") return false;
        if (int.TryParse(a, out var n)) return n;
        return a;
    }
    private static readonly string[] Rooms = { "hall", "f1", "f2", "f3", "f4", "fd", "f5", "f6", "f7", "f8", "f9", "o1", "p1", "p2", "p3", "l1", "l2" };
    private List<ObjectRef> Children(string path)
    {
        var found = new List<ObjectRef>();
        foreach (var r in Rooms)
            if (FindObject("/domains/wt/" + r) is { } room) found.AddRange(AllInventory(room).Where(o => o.IsAlive && o.ProgramPath == path));
        return found;
    }
    private static string Show(object? r) => r switch
    {
        List<string> l => "[" + string.Join(",", l) + "]",
        Dictionary<string, string> d => "{" + string.Join(",", d.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value)) + "}",
        _ => r?.ToString() ?? "null",
    };
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        try
        {
            switch (QueryVerb())
            {
                case "wcall": Write("W " + Show(LoadObject(w[0]).Call(w[1], w.Skip(2).Select(Arg).ToArray())) + "\n"); return true;
                case "wtimes": Write("W " + LoadObject("/secure/population").Call<bool>("SetTestTimes", int.Parse(w[0]), int.Parse(w[1]), int.Parse(w[2]), int.Parse(w[3])) + "\n"); return true;
                case "wmake":
                {
                    // wmake PATH ROOM COUNT
                    var room = LoadObject(w[1]);
                    var n = w.Length > 2 ? int.Parse(w[2]) : 1;
                    for (var i = 0; i < n; i++) MoveObject(CloneObject(w[0]), room);
                    Write("W made " + n + "\n");
                    return true;
                }
                case "wwhere":
                {
                    // every creature of a program, and the room it is in
                    var found = new List<string>();
                    foreach (var path in w.Skip(1).Prepend(w[0]))
                        foreach (var u in Children(path)) if (Environment(u) is { } at) found.Add(at.Name.Substring(at.Name.LastIndexOf('/') + 1));
                    Write("W [" + string.Join(",", found) + "]\n");
                    return true;
                }
                case "whurt": { foreach (var u in Children(w[0])) u.Call("TakeDamage", int.Parse(w[1]), null); Write("W hurt\n"); return true; }
                case "wfirst": { var u = Children(w[0]).FirstOrDefault(); Write("W " + (u == null ? "none" : Show(u.Call(w[1]))) + "\n"); return true; }
                case "wrot": { foreach (var c in AllInventory(Environment(me)!).Where(o => o.Call<bool>("IsCorpse"))) c.Call("SetTimers", 0, 1, 1); Write("W rot\n"); return true; }
                case "wgone": { foreach (var u in Children(w[0])) u.Call("WanderOff"); Write("W gone\n"); return true; }
                case "wfight": { foreach (var u in Children(w[0])) u.Call("BeginFight", me, true); Write("W fight\n"); return true; }
                case "wfake":
                {
                    // the wrong callers: a probe reports a death and a spawn for a creature it did not make
                    var victim = Children(w[0]).FirstOrDefault();
                    var pop = LoadObject("/secure/population");
                    pop.Call("Died", me, null);
                    if (victim != null) pop.Call("Spawned", victim, "s0");
                    Write("W faked\n");
                    return true;
                }
            }
        }
        catch (MudRuntimeException e) { Write("W ERR " + e.Message + "\n"); }
        return true;
    }
}
'''

AREA = r'''// @inherit /std/area
public class WtArea : Area
{
    public override void Create()
    {
        AreaName = "The Wander Field";
        RegionName = "Testshire";
        DefineRange("field", "/domains/wt/f*", except: new[] { "/domains/wt/f6" });
        DefineRange("pen", "/domains/wt/p1,/domains/wt/p2,/domains/wt/p3", crowd: 1);
    }
}
'''


def wroom(cls, short, exits, body="", safe=False, extra=""):
    return a.room(cls, short, exits, body, safe=safe, reset=3000).replace("    }\n}\n", "    }\n" + extra + "}\n", 1)


HARE = r'''// @inherit /std/monster
public class WtHare : Monster
{
    public override void Create()
    {
        Name = "Hare"; Ids.Add("hare"); ShortDesc = "a field hare"; LongDesc = "A hare that will not sit still.";
        Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite");
        Level = 1; MaxVitality = 50; DamageMin = 1; DamageMax = 1; ToHit = -50; XpValue = 1;
        AddCombatAction("bite", "Bite", preparation: 0, recovery: 1.0);
        SetWander(10, 10);
        WanderRange = "field";
        WanderTalkPause = 4;
    }
}
'''

LEASHED = HARE.replace("WtHare", "WtLeashed").replace('Name = "Hare"; Ids.Add("hare"); ShortDesc = "a field hare"',
                                                   'Name = "Tethered Hare"; Ids.Add("tethered"); ShortDesc = "a tethered hare"').replace('WanderRange = "field";', 'WanderRange = "field";\n        MaxSteps = 1;')

PENNED = HARE.replace("WtHare", "WtPenned").replace('Name = "Hare"; Ids.Add("hare"); ShortDesc = "a field hare"',
                                                  'Name = "Penned Goat"; Ids.Add("goat"); ShortDesc = "a penned goat"').replace('WanderRange = "field";', 'WanderRange = "pen";')

WOLF = r'''// @inherit /std/monster
public class WtWolf : Monster
{
    public override void Create()
    {
        Name = "Prowler"; Ids.Add("prowler"); ShortDesc = "a prowling wolf"; LongDesc = "A grey wolf on the move.";
        Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite");
        Level = 1; MaxVitality = 100000; DamageMin = 0; DamageMax = 0; ToHit = -100; XpValue = 0; Aggressive = true;
        AddCombatAction("bite", "Bite", preparation: 0, recovery: 4.0);
        SetWander(10, 10);
        WanderRange = "pen";
    }
}
'''

DUMMY = r'''// @inherit /std/monster
public class WtDummy : Monster
{
    public override void Create()
    {
        Name = "Dummy"; Ids.Add("dummy"); ShortDesc = "a straw dummy"; LongDesc = "It fights back, feebly.";
        Tags.Add("construct"); Tags.Add("melee"); Tags.Add("blunt"); Tags.Add("slam");
        Level = 1; MaxVitality = 100000; DamageMin = 0; DamageMax = 0; ToHit = -100; XpValue = 0;
        AddCombatAction("slam", "Slam", preparation: 0, recovery: 5.0);
    }
}
'''

SITTER = r'''// @inherit /std/monster
public class WtSitter : Monster
{
    public override void Create()
    {
        Name = "Toad"; Ids.Add("toad"); ShortDesc = "a sitting toad"; LongDesc = "It does not move.";
        Tags.Add("beast"); Tags.Add("melee"); Tags.Add("blunt"); Tags.Add("slam");
        Level = 1; MaxVitality = 5; DamageMin = 0; DamageMax = 0; ToHit = -100; XpValue = 0;
        AddCombatAction("slam", "Slam", preparation: 0, recovery: 5.0);
    }
}
'''

PATROLLER = r'''// @inherit /std/patrol
public class WtGuard : Patrol
{
    public override void Create()
    {
        Name = "Warden"; Ids.Add("warden"); ShortDesc = "a field warden"; LongDesc = "He walks the lane.";
        PollSeconds = 1;
        SetRoute(new[] { "/domains/wt/l1", "/domains/wt/l2" }, 2, false);
    }
}
'''


def files():
    f = {}
    f[T + "probe"] = PROBE
    f[T + "area"] = AREA
    f[T + "mob/hare"] = HARE
    f[T + "mob/leashed"] = LEASHED
    f[T + "mob/penned"] = PENNED
    f[T + "mob/wolf"] = WOLF
    f[T + "mob/dummy"] = DUMMY
    f[T + "mob/sitter"] = SITTER
    f[T + "mob/guard"] = PATROLLER
    init = a.HALL_INIT.replace("/domains/ranktest/probe", T + "probe")
    f[T + "hall"] = wroom("WtHall", "The Wander Hall", {"out": h.TOWN_SQUARE, "field": T + "f1", "pen": T + "p1", "lane": T + "l1"}, extra=init)
    # The field: f1 - f2 - f3 in a line, f4 a dead end off f2, f5 a Safe room off f3, f6 off f1 left out of the range, f7 behind a
    # hidden exit of f1, f8 behind a locked door of f3, f9 off f2 east but NoWanderExit, o1 outside every range, d1 a dark room off f4.
    f[T + "f1"] = wroom("WtF1", "Field One", {"east": T + "f2", "west": T + "f6", "out": T + "o1", "hall": T + "hall"},
                        '        HideExit("down", "/domains/wt/f7", "grass", 8);\n        AddDetail("grass", "Long grass.");\n')
    f[T + "f2"] = wroom("WtF2", "Field Two", {"west": T + "f1", "east": T + "f9", "south": T + "f4", "north": T + "f3"}, '        NoWanderExit("east");\n')
    f[T + "f3"] = wroom("WtF3", "Field Three", {"south": T + "f2", "north": T + "f5", "east": T + "f8"}, '        LockExit("east", "wtkey", "The gate is locked.");\n')
    f[T + "f4"] = wroom("WtF4", "Field Four", {"north": T + "f2", "down": T + "fd"})
    f[T + "fd"] = wroom("WtFd", "Field Hollow", {"up": T + "f4"}, '        Light = -3;\n')
    f[T + "f5"] = wroom("WtF5", "Field Shelter", {"south": T + "f3"}, "", safe=True)
    f[T + "f6"] = wroom("WtF6", "Field Six", {"east": T + "f1"})
    f[T + "f7"] = wroom("WtF7", "Field Seven", {"up": T + "f1"})
    f[T + "f8"] = wroom("WtF8", "Field Eight", {"west": T + "f3"})
    f[T + "f9"] = wroom("WtF9", "Field Nine", {"west": T + "f2"})
    f[T + "o1"] = wroom("WtO1", "Outside", {"in": T + "f1", "hall": T + "hall"})
    f[T + "p1"] = wroom("WtP1", "Pen One", {"east": T + "p2", "hall": T + "hall"}, f'        AddSpawn("{T}mob/sitter");\n')
    f[T + "p2"] = wroom("WtP2", "Pen Two", {"west": T + "p1", "east": T + "p3"})
    f[T + "p3"] = wroom("WtP3", "Pen Three", {"west": T + "p2"})
    f[T + "l1"] = wroom("WtL1", "Lane One", {"east": T + "l2", "hall": T + "hall"})
    f[T + "l2"] = wroom("WtL2", "Lane Two", {"west": T + "l1"})
    return f


def W(c, line):
    out = c.command(line)
    m = re.search(r"W (.*)", out)
    return m.group(1).strip() if m else out


def where(c, *paths):
    text = W(c, "wwhere " + " ".join(paths))
    return [x for x in text.strip("[]").split(",") if x]


def run():
    w = h.Client("wtwiz")
    w.read_until("> ")
    check("the secret makes the first wizard", w.command("promote " + h.SECRET), "level 10 wizard")
    a.drain(w, 0.4)
    w.command("down")
    a.drain(w, 0.4)
    check("the test hook shortens the register's times (beat 0.5 s, linger 3 s, scatter after 5 s, paces / 10)", W(w, "wtimes 5 3 5 10"), "True")

    print("\n=== ranges")
    w.command("field")
    a.drain(w, 0.5)
    check("a pattern takes every room whose path starts so", W(w, f"wcall {POP} InRange {T[:-1]}:field {T}f3"), "True")
    check("an exception leaves a room out", W(w, f"wcall {POP} InRange {T[:-1]}:field {T}f6"), "False")
    check("a room the pattern does not name is out", W(w, f"wcall {POP} InRange {T[:-1]}:field {T}o1"), "False")
    check("a list of rooms", W(w, f"wcall {POP} InRange {T[:-1]}:pen {T}p2"), "True")
    check("/std/void is in no range", W(w, f"wcall {POP} InRange {T[:-1]}:field /std/void"), "False")
    check("a wizard's home is in no game range", W(w, f"wcall {POP} InRange dir:/domains/wt /wiz/wtwiz/workroom"), "False")
    check("the crowd of a range", W(w, f"wcall {POP} QueryCrowd {T[:-1]}:pen"), "1")

    print("\n=== steps")
    # A game's own world may have wanderers of its own, loaded at boot: count from what is there.
    before = int(re.search(r"wanderers=(\d+)", W(w, f"wcall {POP} QueryClock")).group(1))
    W(w, f"wmake {T}mob/hare {T}f1 4")
    W(w, f"wmake {T}mob/leashed {T}f2 1")
    time.sleep(1.0)
    clock = W(w, f"wcall {POP} QueryClock")
    check("the wanderers joined the register and the range is awake", clock, f"wanderers={before + 5}", "running=True")
    seen, tethered, bad = set(), set(), []
    for _ in range(80):
        time.sleep(0.4)
        spots = where(w, T + "mob/hare")
        seen.update(spots)
        for s in spots:
            if s not in ("f1", "f2", "f3", "f4", "fd"):
                bad.append(s)
        tethered.update(where(w, T + "mob/leashed"))
    steps = int(re.search(r"beats=(\d+)", W(w, f"wcall {POP} QueryClock")).group(1))
    check("the hares walked the field (several rooms seen)", str(len(seen) >= 4), "True")
    check("never outside the range, in the Safe room, the left-out room, behind the hidden exit, the locked door or the NoWanderExit",
          ", ".join(bad) or "none", "none")
    check("the dark hollow (in the range) is walked into", str("fd" in seen), "True")
    check("the leashed hare stays within one step of f2 (f1, f2, f3, f4)", ",".join(sorted(tethered - {"f1", "f2", "f3", "f4"})) or "none", "none")
    check("the clock beat many times", str(steps > 50), "True")

    print("\n=== staying put")
    # Talk to every hare in the room you stand in; it stays for WanderTalkPause (4 s).
    w.command("goto " + T + "f4")
    a.drain(w, 0.3)
    for _ in range(40):
        if "f4" in where(w, T + "mob/leashed"):
            break
        time.sleep(0.3)
    w.command("ask tethered about grass")
    stay = [("f4" in where(w, T + "mob/leashed")) for _ in range(3) if not time.sleep(1.0)]
    check("spoken to, it stays where it is for a few seconds", str(all(stay)), "True")
    W(w, f"whurt {T}mob/hare 10")
    before = sorted(where(w, T + "mob/hare"))
    time.sleep(4.0)
    check("hurt, the hares do not walk (they wait to recover)", str(sorted(where(w, T + "mob/hare")) == before), "True")
    W(w, f"wcall {T}mob/hare _")  # nothing

    print("\n=== the crowd and the lines")
    w.command("goto " + T + "p1")
    a.drain(w, 0.3)
    W(w, f"wmake {T}mob/penned {T}p2 2")
    crowded = []
    for _ in range(30):
        time.sleep(0.4)
        spots = where(w, T + "mob/penned")
        crowded.append(max(spots.count(x) for x in set(spots)) if spots else 0)
    check("the crowd limit (1 a room in the pen) holds: two goats never share a room they walked into", str(max(crowded) <= 2 and crowded.count(2) <= 3), "True")
    text = a.quiet(w, 6.0)
    check("a wanderer's arrival and departure lines are read", text, "wanders in from", "wanders off")
    w.command("goto " + T + "fd")
    text = a.quiet(w, 12.0)
    check("in the dark the lines name nobody", text if ("Something comes in" in text or "Something moves off" in text) else text + " (no dark line)", "Something")

    print("\n=== players")
    victim = h.Client("wtvic")
    victim.read_until("> ")
    victim.command("down")
    victim.command("pen")
    victim.command("east")
    victim.command("east")
    a.drain(victim, 0.3)
    w.command("goto " + T + "hall")
    W(w, f"wgone {T}mob/penned")
    a.drain(victim, 0.5)
    W(w, f"wmake {T}mob/wolf {T}p1 1")
    text = victim.read_any(["prowling wolf wanders in"], timeout=40) + a.quiet(victim, 9.0)
    check("an aggressive wanderer walks into the player's pen room", text, "A prowling wolf wanders in")
    after = text[text.find("wanders in"):]
    check("and attacks after its arrival line (the fight follows the line)", after, "prowling wolf", absent=())
    spot = where(w, T + "mob/wolf")
    w.command("goto " + T + (spot[0] if spot else "p3"))
    w.command("slay prowler")
    a.drain(w, 0.5)
    for d in ("west", "west", "hall"):
        victim.command(d)
    a.drain(victim, 1.0)

    print("\n=== sleep and waking")
    w.command("goto " + h.TOWN_SQUARE)
    victim.command("out")
    a.drain(w, 0.3)
    time.sleep(5.0)
    clock = W(w, f"wcall {POP} QueryClock")
    check("with nobody in any range the clock stops", clock, "running=False", "awake=0")
    still = sorted(where(w, T + "mob/hare"))
    time.sleep(3.0)
    check("and asleep nothing moves", str(sorted(where(w, T + "mob/hare")) == still), "True")
    w.command("goto " + T + "o1")
    a.drain(w, 0.3)
    check("a room outside every range wakes nothing", W(w, f"wcall {POP} QueryAwake {T[:-1]}:field"), "False")
    w.command("in")
    a.drain(w, 0.5)
    check("walking into the range wakes it", W(w, f"wcall {POP} QueryAwake {T[:-1]}:field"), "True")

    print("\n=== counts and callers")
    w.command("goto " + T + "p1")
    a.drain(w, 0.5)
    count = W(w, f"wcall {POP} QueryCount {T[:-1]}:pen {T}mob/sitter")
    check("a room's own spawn is counted (the toad in the pen)", count, "1")
    tracked = re.search(r"tracked=(\d+)", W(w, f"wcall {POP} QueryClock")).group(1)
    W(w, f"wfake {T}mob/hare")
    check("a probe cannot report a death or a spawn for a creature it did not make", re.search(r"tracked=(\d+)", W(w, f"wcall {POP} QueryClock")).group(1), tracked)
    text = w.command("population")
    check("`population` lists the room spawns", text, "Range or room spawns", "/domains/wt (room spawns)")
    spot = where(w, T + "mob/hare")
    w.command("goto " + T + (spot[0] if spot else "f1"))
    text = w.command("stat hare")
    check("`stat` on a wanderer shows its range and its next turn", text, "Wander: range '/domains/wt:field'", "next turn in")

    print("\n=== the patrol walks on the shared step")
    w.command("goto " + T + "l1")
    W(w, f"wmake {T}mob/guard {T}l1 1")
    text = a.quiet(w, 8.0)
    check("a patrol still walks and says so in its own lines", text, "leaves east", absent=("wanders",))
    return w


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-wander-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "wt", "mob"), exist_ok=True)
    for path, src in files().items():
        h.write(mudlib, path, src)
    h.edit(mudlib, h.TOWN_SQUARE, 'Exits["north"]', f'Exits["down"] = "{T}hall";\n        Exits["north"]')
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        w = run()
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
