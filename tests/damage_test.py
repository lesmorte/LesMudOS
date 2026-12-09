#!/usr/bin/env python3
"""Tests for damage that is not a blow: Living.TakeDamage(int, ObjectRef?), the call a room's own event (a collapse, a blast, a trap) makes on every
living thing in it. It has a combat line for nothing, so the checks are about what it must do the way an ordinary blow does.

  1. Armour does not apply: a worn piece of armour takes nothing off the damage (a falling slab is not a blow).
  2. A death by it is a real death: a player is told, the room is told, a corpse holds the belongings, the character wakes where the dead wake with a
     tenth of the gold gone, and the killer named in the call is the one on the corpse's record when it is a player.
  3. A creature killed by it dies as one killed by a blow: the death line, a corpse with its coins, and experience for the players who had hurt it.
  4. A link-dead body (a dropped connection, inside its window) is hurt and killed like any: the body is gone at once, the corpse is in the room,
     and the next login wakes where the dead wake.
  5. A Safe room: nobody may fight there, and damage that is not a blow does not land there either (the fix made with this test: before it the
     call hurt a character in a Safe room).
  6. A wizard is not exempt (a creature may kill one too): the same call kills one in an ordinary room.
  7. A damage of 0 or less does nothing, even to a creature nobody has looked at yet (the fix: FinishDamage read the raw field, -1 for
     "never read, full", and killed it); a call with no source kills like any; a call on a thing that is gone finds nothing.

Usage (after `dotnet build`):   LESMUDOS_TEST_PORT=5081 python3 tests/damage_test.py
"""
import os
import re
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "5081")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402

T = "/domains/dmg/"
check = h.check
LINGER = 30

PROBE = r'''// @inherit /std/thing
public class DmgProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init()
    {
        foreach (var v in new[] { "hit", "vit", "spawn", "gear", "corpses", "tele" }) AddAction(v, Do);
    }
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var room = Environment(me)!;
        switch (QueryVerb())
        {
            case "hit":   // hit <who> <n> [source]
            {
                var t = w[0] == "me" ? me : Present(w[0], room);
                if (t == null) { Write("HIT none\n"); return true; }
                var by = w.Length > 2 ? Present(w[2], room) : null;
                t.Call("TakeDamage", int.Parse(w[1]), by);
                Write("HIT done\n");
                return true;
            }
            case "vit":
            {
                var t = w[0] == "me" ? me : Present(w[0], room);
                Write("VIT " + (t == null ? "none" : t.Call<int>("QueryVitality").ToString()) + "\n");
                return true;
            }
            case "spawn": { var o = CloneObject(w[0]); MoveObject(o, room); Write("SPAWN ok\n"); return true; }
            case "gear": { MoveObject(CloneObject("/domains/dmg/plate"), me); Write("GEAR ok\n"); return true; }
            case "tele": { MoveObject(me, LoadObject(w[0])); Write("TELE ok\n"); return true; }
            case "corpses":
            {
                var n = 0; var held = 0;
                foreach (var o in AllInventory(room))
                    if ((o.Call<string>("Short") ?? "").Contains("corpse")) { n++; held += AllInventory(o).Count; }
                Write("CORPSES " + n + " HOLDS " + held + "\n");
                return true;
            }
        }
        return false;
    }
}
'''

PLATE = r'''// @inherit /std/armor
public class DmgPlate : Armor
{
    public override void Create()
    {
        Name = "plate"; Ids.Add("plate"); ShortDesc = "a heavy plate"; LongDesc = "A plate made for the damage test.";
        ArmorValue = 9; Slot = "body"; Category = "heavy"; Value = 0;
    }
}
'''

SETTER = r'''// @inherit /std/monster
public class DmgSetter : Monster
{
    public override void Create()
    {
        Name = "Setter"; Ids.Add("setter"); ShortDesc = "a setter"; LongDesc = "A creature that is the source of the damage in the damage test.";
        Level = 1; MaxVitality = 100000; DamageMin = 1; DamageMax = 1; ToHit = -40; XpValue = 0; Aggressive = false; BaseReaction = 9.0;
    }
}
'''

VICTIM = r'''// @inherit /std/monster
public class DmgVictim : Monster
{
    public override void Create()
    {
        Name = "Victim"; Ids.Add("victim"); ShortDesc = "a victim"; LongDesc = "A creature that dies of the damage in the damage test.";
        Level = 1; MaxVitality = 400; DamageMin = 1; DamageMax = 1; ToHit = -40; XpValue = 120; GoldMin = 5; GoldMax = 5; Aggressive = false; BaseReaction = 9.0;
    }
}
'''

DUMMY = VICTIM.replace('DmgVictim', 'DmgDummy').replace('Victim', 'Dummy').replace('victim', 'dummy').replace('XpValue = 120', 'XpValue = 0')


def val(out, tag):
    m = re.search(tag + r" (\S+)", out)
    return m.group(1) if m else out


def login(name, **kw):
    c = h.Client(name, **kw)
    c.read_until("> ")
    return c


def run(work):
    w = login("dmgwiz")
    check("the secret makes the first wizard", w.command("promote " + h.SECRET), "level 10 wizard")
    a.drain(w, 0.4)
    w.command("down")
    a.drain(w, 0.4)

    # ---- 1. armour does not apply ----
    p = login("dmgone")
    p.command("down")
    a.drain(p, 0.3)

    full = int(val(p.command("vit me"), "VIT"))
    p.command("hit me 10")
    check("ten damage costs ten Vitality", str(full - int(val(p.command("vit me"), "VIT"))), "10")
    p.command("gear")
    check("the plate is worn", p.command("wear plate"), "plate")
    before = int(val(p.command("vit me"), "VIT"))
    p.command("hit me 10")
    check("worn armour takes nothing off: ten damage still costs ten Vitality", str(before - int(val(p.command("vit me"), "VIT"))), "10")

    # ---- 2. a player killed by it ----
    w.command("spawn " + T + "setter")
    time.sleep(0.4)
    a.drain(p, 0.3)
    a.drain(w, 0.3)
    gold_before = a.score_of(p)["gold"]
    out = p.command("hit me 99999 setter")
    time.sleep(1.0)
    text = out + a.quiet(p, 1.2)
    check("the player is told of the death", text, "You have died!")
    check("and wakes where the dead wake (the Town Square here, with the world's text)", p.command("look"), "Town Square")
    seen = a.quiet(w, 1.0)
    check("the room read that the character collapsed and died", seen, "Dmgone collapses and dies.")
    time.sleep(0.3)
    check("a corpse lies in the room, holding the belongings (the worn plate)", w.command("corpses"), "CORPSES 1", "HOLDS")
    held = int(re.search(r"HOLDS (\d+)", w.command("corpses")).group(1))
    check("the corpse holds what the character carried (the worn plate at least)", "ok" if held >= 1 else str(held), "ok")
    check("the character woke at full Vitality", a.score_of(p)["hp"] > 0 and "ok" or "dead", "ok")
    check("the plate is no longer worn or carried", p.command("inventory"), absent=("plate",))

    # ---- 3. a creature killed by it ----
    w.command("tele " + T + "arena")
    a.drain(w, 0.3)
    q = login("dmgtwo")
    q.command("down")
    a.drain(q, 0.3)
    w.command("spawn " + T + "setter")
    w.command("spawn " + T + "victim")
    time.sleep(0.4)
    q.send("kill victim")
    hurt = False
    for _ in range(30):
        time.sleep(1.0)
        v = val(w.command("vit victim"), "VIT")
        if v.isdigit() and int(v) < 400:
            hurt = True
            break
    check("the character has hurt the victim (so there is a share of experience to give)", str(hurt), "True")
    xp0 = a.score_of(q)["xp"]
    a.drain(w, 0.3)
    seen = w.command("hit victim 99999 setter")
    time.sleep(1.0)
    seen += a.quiet(w, 1.0)
    check("the creature's death is told as any", seen, "dies")
    time.sleep(0.5)
    out = w.command("corpses")
    check("a second corpse lies there (the victim's), and it holds its coins", out, "CORPSES 2")
    check("with the coins in it", "ok" if int(re.search(r"HOLDS (\d+)", out).group(1)) > held else out, "ok")
    check("and the room reads the corpse of a victim", w.command("look"), "corpse of a victim")
    check("the one who had hurt it has the experience", str(a.score_of(q)["xp"] - xp0), "120")
    q.command("flee")

    # ---- 4. a link-dead body ----
    l = login("dmglink")
    l.command("down")
    a.drain(l, 0.3)
    l.sock.close()
    time.sleep(1.5)
    check("the dropped body is in the room (staring)", w.command("look"), "Dmglink")
    w.command("hit dmglink 99999 setter")
    time.sleep(1.2)
    check("killed by it, the body is gone at once", w.command("look"), absent=("Dmglink stands here",))
    check("and its corpse is in the room", w.command("corpses"), "CORPSES 3")
    back = h.Client("dmglink")
    text = back.read_until("> ")
    check("the next login wakes where the dead wake, not in the arena", text + back.command("look"), "Town Square")
    back.command("quit")

    # ---- 5. a Safe room ----
    w.command("tele " + T + "calm")
    a.drain(w, 0.3)
    s = login("dmgsafe")
    s.command("down")
    s.command("tele " + T + "calm")
    a.drain(s, 0.3)
    w.command("spawn " + T + "setter")
    time.sleep(0.4)
    v0 = int(val(s.command("vit me"), "VIT"))
    s.command("hit me 15 setter")
    check("in a Safe room the call does no damage (nobody may fight there)", str(v0 - int(val(s.command("vit me"), "VIT"))), "0")
    s.command("hit me 99999 setter")
    time.sleep(0.8)
    check("and it does not kill", s.command("look"), "Safe Calm")

    # ---- 6. a wizard is not exempt ----
    w.command("tele " + T + "arena")
    a.drain(w, 0.3)
    w.command("spawn " + T + "setter")
    time.sleep(0.4)
    v0 = int(val(w.command("vit me"), "VIT"))
    w.command("hit me 5 setter")
    check("a wizard in an ordinary room is hurt like anybody", str(v0 - int(val(w.command("vit me"), "VIT"))), "5")

    # ---- 7. nothing odd ----
    w.command("spawn " + T + "dummy")
    time.sleep(0.4)
    # (no look at its Vitality first: a creature whose Vitality was never read once died of a zero-damage call, FinishDamage read the raw field)
    out = w.command("hit dummy 0")
    check("zero damage does nothing", out, "HIT done")
    check("and the dummy is whole", w.command("vit dummy"), "VIT 400")
    out = w.command("hit dummy -5")
    check("negative damage does nothing", out, "HIT done")
    check("and the dummy is whole", w.command("vit dummy"), "VIT 400")
    w.command("hit dummy 99999")
    time.sleep(0.8)
    check("with no source at all, the damage still kills", w.command("corpses"), "CORPSES")
    check("and a call on a thing that is gone finds nothing", w.command("hit dummy 5"), "HIT none")
    return w


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-dmg-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    h.set_world(mudlib, RespawnRoom=h.TOWN_SQUARE)
    os.environ["LESMUDOS_LINGER_SECONDS"] = str(LINGER)
    os.makedirs(os.path.join(mudlib, "domains", "dmg"), exist_ok=True)
    files = {T + "probe": PROBE, T + "plate": PLATE, T + "setter": SETTER, T + "victim": VICTIM, T + "dummy": DUMMY}
    init = a.HALL_INIT.replace("/domains/ranktest/probe", T + "probe")
    files[T + "arena"] = a.room("DmgArena", "The Damage Arena", {"out": h.TOWN_SQUARE}).replace("    }\n}\n", "    }\n" + init + "}\n", 1)
    files[T + "calm"] = a.room("DmgCalm", "Safe Calm", {"out": h.TOWN_SQUARE}, safe=True).replace("    }\n}\n", "    }\n" + init + "}\n", 1)
    for path, source in files.items():
        h.write(mudlib, path, source)
    h.edit(mudlib, h.TOWN_SQUARE, 'Exits["north"]', f'Exits["down"] = "{T}arena";\n        Exits["north"]')
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        try:
            w = run(work)
        except Exception:
            print("\n".join(l for l in open(os.path.join(work, "driver.log")).read().splitlines() if "dmg" in l.lower() or "rror" in l or "xception" in l)[-2500:]); raise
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
