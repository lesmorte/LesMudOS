#!/usr/bin/env python3
"""End-to-end test of creatures recovering after a fight (docs/BUILDING.md, "Creatures recover after a fight").

Starts the driver against a temporary copy of the mudlib with test-only creatures (a plain one, a summoner with a helper, one that opts out) and plays:
  1. a creature wounded, drained of Focus and Endurance and slowed is left alone for more than 20 seconds: it is whole again, the effect is gone, and a
     bystander reads one line; before the 20 seconds are up it is still wounded; damage with no fight at all is recovered too;
  2. an enemy in the room keeps the fight alive: a player who stays, and a player whose connection has dropped, give no recovery;
  3. a summoner's helper leaves when the summoner recovers (one line), the summoner may call again in the next fight, and the helper is
     left alone if its summoner is killed;
  4. a creature that opts out keeps its wounds; a spawned creature that is killed is replaced by a whole one at the room's reset.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4877 python3 tests/recovery_test.py
"""
import os
import re
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4877")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402

T = "/domains/rectest/"
check = h.check
RECOVERY = 20   # RecoverySeconds in /std/npc

PROBE = r'''// @inherit /std/thing
public class RecProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("rec", Do); }
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var room = w.Length > 1 && w[0] != "tele" ? LoadObject("/domains/rectest/" + w[1]) : Environment(me)!;
        ObjectRef? Find(string id) => AllInventory(room).FirstOrDefault(o => o != me && o.IsAlive && o.Call<bool>("IsCreature") && o.Call<bool>("Id", id));
        switch (w[0])
        {
            case "spawn": MoveObject(CloneObject("/domains/rectest/" + w[2]), room); Write("REC spawned\n"); return true;
            case "tele": MoveObject(me, LoadObject("/domains/rectest/" + w[1])); Write("REC tele\n"); return true;
            case "count": Write("REC count " + AllInventory(room).Count(o => o != me && o.IsAlive && o.Call<bool>("IsCreature") && !o.Call<bool>("IsDead") && o.Call<bool>("Id", w[2])) + "\n"); return true;
            case "drain": Find(w[2])!.Call("SetResources", 0, 0); Write("REC drained\n"); return true;
            case "slow": Find(w[2])!.Call("AddEffect", "rectest", "Slow", 300, "", 1.5, 0); Write("REC slowed\n"); return true;
            case "hurt": Find(w[2])!.Call("ApplyDamage", int.Parse(w[3]), (ObjectRef?)null); Write("REC hurt\n"); return true;
            case "kill": Find(w[2])!.Call("Die", (ObjectRef?)null); Write("REC killed\n"); return true;
            case "state":
            {
                var o = Find(w[2]);
                if (o == null) { Write("REC state none\n"); return true; }
                Write($"REC state vit={o.Call<int>("QueryVitality")}/{o.Call<int>("QueryMaxVitality")} end={o.Call<int>("QueryEndurance")}/{o.Call<int>("QueryMaxEndurance")} foc={o.Call<int>("QueryFocus")}/{o.Call<int>("QueryMaxFocus")} slow={o.Call<bool>("QueryHasEffect", "rectest")} fighting={o.Call<bool>("QueryInCombat")}\n");
                return true;
            }
        }
        return false;
    }
}
'''


def creature(cls, ident, extra="", actions=None, body=""):
    actions = actions or '        AddCombatAction("nip", "Nip", preparation: 0, recovery: 0.5);'
    return f"""// @inherit /std/monster
public class {cls} : Monster
{{
    public override void Create()
    {{
        Name = "{ident.title()}"; Ids.Add("{ident}"); ShortDesc = "the {ident}"; LongDesc = "A creature made for the recovery test.";
        Level = 1; MaxVitality = 600; MaxEndurance = 30; MaxFocus = 20; DamageMin = 1; DamageMax = 1; ToHit = -40; Armor = 0; Dodge = 0; XpValue = 0;
        Aggressive = false; BaseReaction = 1.0; {extra}
{actions}
    }}
{body}}}
"""


CHIEF = creature("RecChief", "chief", actions='''        AddCombatAction("nip", "Nip", preparation: 0, recovery: 0.5);
        AddCombatAction("call", "Call", preparation: 0, recovery: 0.5, kind: "summon");''', body='''
    private bool called;
    protected override CombatAction ChooseAction(ObjectRef target) => called ? FindAction("nip")! : FindAction("call")!;
    protected override void Special(CombatAction action, ObjectRef? target)
    {
        if (action.Kind != "summon" || target == null || Environment() is not { } room) return;
        called = true;
        var helper = CloneObject("/domains/rectest/helper");
        MoveObject(helper, room);
        AddHelper(helper);
        helper.Call("JoinFight", target, Self);
    }
    protected override void Recovered() { called = false; }
''')


def room_source(cls, short, exits, body="", init=""):
    ex = "".join(f'        Exits["{d}"] = "{p}";\n' for d, p in exits.items())
    return f"""// @inherit /std/room
public class {cls} : Room
{{
    public override void Create()
    {{
        ShortDesc = "{short}"; LongDesc = "A room made for the recovery test.";
        ResetSeconds = 5;
{ex}{body}    }}
{init}}}
"""


HALL_INIT = """    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who != null && Interactive(who) && Present("probe", who) == null) MoveObject(CloneObject("/domains/rectest/probe"), who);
    }
"""


def files():
    return {
        T + "probe": PROBE,
        T + "rat": creature("RecRat", "rat"),
        T + "helper": creature("RecHelper", "helper"),
        T + "chief": CHIEF,
        T + "penrat": creature("RecPenRat", "rat", extra="GoldMin = 1; GoldMax = 1;", body="    public int CorpseSeconds { get; set; } = 3;\n"),   # it leaves a coin, so its corpse is not empty and rots after 3 seconds
        T + "stubborn": creature("RecStubborn", "stubborn", extra="NoRecovery = true;"),
        T + "hall": room_source("RecHall", "Recovery Hall", {"up": "/domains/town/square", "arena": T + "arena", "pen": T + "pen"}, init=HALL_INIT),
        T + "arena": room_source("RecArena", "Recovery Arena", {"out": T + "hall"}),
        T + "pen": room_source("RecPen", "Recovery Pen", {"out": T + "hall"}, f'        AddSpawn("{T}penrat");\n'),
    }


def rec(c, line):
    a.drain(c, 0.3)
    out = c.command("rec " + line)
    m = re.search(r"REC (.*)", out)
    return m.group(1).strip() if m else out


def state(c, ident, room="arena"):
    out = rec(c, f"state {room} {ident}")
    m = re.search(r"vit=(\d+)/(\d+) end=(\d+)/(\d+) foc=(\d+)/(\d+) slow=(\w+) fighting=(\w+)", out)
    if not m:
        return {"raw": out}
    v, mv, e, me, f, mf = (int(m.group(i)) for i in range(1, 7))
    return {"vit": v, "maxvit": mv, "end": e, "maxend": me, "foc": f, "maxfoc": mf, "slow": m.group(7) == "True", "fighting": m.group(8) == "True",
            "whole": v == mv and e == me and f == mf, "raw": out}


def count(c, ident, room="arena"):
    for _ in range(4):
        m = re.search(r"count (\d+)", rec(c, f"count {room} {ident}"))
        if m:
            return int(m.group(1))
        time.sleep(0.4)
    return -1


def wait(clients, seconds):
    """Wait while the clients stay awake; returns what each one was told."""
    texts = [""] * len(clients)
    end = time.time() + seconds
    while time.time() < end:
        for i, c in enumerate(clients):
            texts[i] += a.quiet(c, min(1.0, max(0.1, end - time.time())))
        time.sleep(0.05)
    return texts


def clear_arena(p):
    for who in ("rat", "chief", "helper", "stubborn"):
        while count(p, who) > 0:
            rec(p, f"kill arena {who}")
            time.sleep(0.3)


def step_pen(o, ob):
    print("\n=== respawning still works")
    o.command("rec tele pen")
    wait([ob], 7)
    check("the pen holds its spawned creature", str(count(o, "rat", "pen")), "1")
    rec(o, "hurt pen rat 100")
    rec(o, "kill pen rat")
    check("while its corpse lies there nothing replaces it (as before)", str(count(o, "rat", "pen")), "0")
    wait([ob], 12)
    check("once the corpse has crumbled, the room's reset brings a new one", str(count(o, "rat", "pen")), "1")
    check("... that is whole", str(state(o, "rat", "pen").get("whole")), "True")
    o.command("rec tele hall")


def run(work):
    p = h.Client("recpat")
    p.read_until("> ")
    p.command("down")
    o = h.Client("recobs")
    o.read_until("> ")
    o.command("down")
    a.drain(p, 0.4)
    a.drain(o, 0.4)
    o.command("rec tele arena")

    if os.environ.get("REC_ONLY") == "pen":   # a quick run of the respawn check only
        ob = h.Client("recwatch")
        ob.read_until("> ")
        ob.command("down")
        step_pen(o, ob)
        return o

    # ---- 1. a wounded, drained, slowed creature left alone ----
    print("\n=== a wounded creature left alone for more than 20 seconds is whole again")
    rec(p, "spawn arena rat")
    p.command("rec tele arena")
    check("a new creature is whole", str(state(p, "rat")["whole"]), "True")
    p.command("kill rat")
    wait([p], 7)
    s = state(p, "rat")
    check("the player has wounded it", str(s.get("vit", 99999) < s.get("maxvit", 0)), "True")
    rec(p, "drain arena rat")
    rec(p, "slow arena rat")
    a.drain(o, 0.3)
    rec(p, "tele hall")
    t0 = time.time()
    wait([o], 12)
    s = state(p, "rat")
    check("12 seconds after the last enemy left it is still wounded (vitality)", str(s["vit"] < s["maxvit"]), "True")
    check("... still drained of Focus and Endurance", str(s["foc"] < s["maxfoc"] and s["end"] < s["maxend"]), "True")
    check("... and still slowed", str(s["slow"]), "True")
    seen = wait([o], RECOVERY + 13 - (time.time() - t0))[0]   # past the 30 seconds after which the player's own fight with it is forgotten, too
    s = state(p, "rat")
    check("after 20 seconds with no enemy in the room it has full Vitality, Endurance and Focus", str(s["whole"]), "True")
    check("... and the slow is gone", str(s["slow"]), "False")
    check("a bystander in the room read one plain line about it", str(len(re.findall(r"The rat's wounds have closed\.", seen))), "1")
    p.command("rec tele arena")
    check("a player who comes back finds it whole", str(state(p, "rat")["whole"]), "True")
    p.command("rec tele hall")
    clear_arena(p)

    print("\n=== damage with no fight at all is recovered too")
    rec(p, "spawn arena rat")
    rec(p, "hurt arena rat 100")
    check("a creature hurt by something that is not an enemy is wounded", str(state(p, "rat")["vit"]), "500")
    seen = wait([o], RECOVERY + 5)[0]
    check("... and is whole after 20 seconds", str(state(p, "rat")["whole"]), "True")
    check("... with one line for the bystander", str(len(re.findall(r"wounds have closed", seen))), "1")
    clear_arena(p)

    # ---- 2. an enemy in the room keeps the fight alive ----
    print("\n=== an enemy still in the room keeps the fight alive")
    rec(p, "spawn arena rat")
    p.command("rec tele arena")
    p.command("kill rat")
    a.drain(o, 0.3)
    seen = wait([p, o], RECOVERY + 8)[1]
    s = state(p, "rat")
    check("a player who stays in the room: no recovery line", seen, absent=("wounds have closed",))
    check("... and it is still fighting", str(s["fighting"]), "True")
    p.command("rec tele hall")
    clear_arena(p)

    rec(p, "spawn arena rat")
    p.sock.close()
    p = h.Client("recdrop")
    p.read_until("> ")
    p.command("down")
    o2 = h.Client("recseer")
    o2.read_until("> ")
    o2.command("down")
    o2.command("rec tele arena")
    p.command("rec tele arena")
    p.command("kill rat")
    wait([p], 4)
    a.drain(o2, 0.3)
    p.sock.close()  # the connection drops; the body lingers in the room (a minute) and is still the creature's enemy
    seen = wait([o2], RECOVERY + 8)[0]
    s = state(o2, "rat")
    check("a player whose connection has dropped (the body is still in the room): no recovery line", seen, "eyes go blank", absent=("wounds have closed",))
    check("... and the creature has not recovered", str(s.get("vit", 0) < s.get("maxvit", 0)), "True")
    o2.command("rec tele hall")
    clear_arena(o2)
    o = o2

    # ---- 3. a summoner's helpers ----
    print("\n=== a summoner's helpers leave when it recovers, and it may call again")
    rec(o, "spawn arena chief")
    o.command("rec tele arena")
    o.command("kill chief")
    wait([o], 8)
    check("the summoner has called a helper", str(count(o, "helper")), "1")
    ob = h.Client("recwatch")
    ob.read_until("> ")
    ob.command("down")
    ob.command("rec tele arena")
    a.drain(ob, 0.3)
    o.command("rec tele hall")
    t0 = time.time()
    seen = wait([ob], RECOVERY + 6)[0]
    check("20 seconds after the fight the helper is gone", str(count(o, "helper")), "0")
    check("the room read one line as it left", str(len(re.findall(r"The helper slinks away\.", seen))), "1")
    check("the summoner is whole", str(state(o, "chief")["whole"]), "True")
    o.command("rec tele arena")
    o.command("kill chief")
    wait([o], 8)
    check("next fight: it calls a helper again (the flag was cleared)", str(count(o, "helper")), "1")
    o.command("rec tele hall")

    print("\n=== a summoner that is killed leaves its helpers as they are")
    rec(o, "kill arena chief")
    wait([ob], RECOVERY + 6)
    check("the helper is still there after the summoner's death", str(count(o, "helper")), "1")
    clear_arena(o)
    o.command("rec tele hall")

    # ---- 4. opt out; respawn ----
    print("\n=== a creature that opts out keeps its wounds")
    rec(o, "spawn arena stubborn")
    rec(o, "hurt arena stubborn 100")
    wait([ob], RECOVERY + 5)
    s = state(o, "stubborn")
    check("a creature with NoRecovery is still wounded", str(s["vit"]), "500")
    clear_arena(o)

    step_pen(o, ob)
    return o


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-recovery-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib, novice=True, lit=True)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "rectest"), exist_ok=True)
    for path, source in files().items():
        h.write(mudlib, path, source)
    h.edit(mudlib, "/domains/town/square", 'Exits["north"]', f'Exits["down"] = "{T}hall";\n        Exits["north"]')
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        chief = run(work)
        time.sleep(1)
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
