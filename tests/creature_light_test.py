#!/usr/bin/env python3
"""Tests for creatures and light (docs/BUILDING.md, "Light and darkness"; docs/specs/light.md): a creature that senses by feel, a creature that
carries a real light and puts it out, and water.

Test-only fixtures (a real room, creatures and lights under /domains/ltest, in a trusted tree as a game's content is) and a probe object that gives a
wizard the verbs to read the numbers.

  1. The tag: Feel = true gives the tag "feel" (senses family) and nothing else changes; a creature without it has no such tag.
  2. The notice adjustment (/secure/light NoticeAdjust): in a lit room, in a dark room and in a pitch-black room (Light -2), with and without a lit
     light carried by the sneaker, for a creature that sees in the dark, one that does not, and one that senses by feel (always 0).
  3. A creature that carries a lit light: it lights its room (a pitch-black room is dim), it puts the light out when a character arrives carrying a
     lit light (the room is then darker than with the light alone), it lights it again when nobody carries one, and what its death does is its own to say: the lamp falls into the room as it was, so the test bearer puts it out first.
  4. Water: a lit light that is carried into a wet room stays lit; one that is dropped there goes out.

Usage (after `dotnet build`):   LESMUDOS_TEST_PORT=5073 python3 tests/creature_light_test.py
"""
import os
import re
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "5073")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402

T = "/domains/ltest/"
check = h.check

PROBE = r'''// @inherit /std/thing
public class LtProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init()
    {
        foreach (var v in new[] { "lvl", "adj", "spawn", "slay", "tele", "givetorch", "tag", "lampstate", "carries", "wetnow" }) AddAction(v, Do);
    }
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var light = LoadObject("/secure/light");
        var room = Environment(me)!;
        switch (QueryVerb())
        {
            case "lvl": Write("LVL " + light.Call<int>("QueryLevel", room) + "\n"); return true;
            case "adj":
            {
                var c = Present(w[0], room);
                Write("ADJ " + (c == null ? "none" : light.Call<int>("NoticeAdjust", room, me, c).ToString()) + "\n");
                return true;
            }
            case "spawn": { var o = CloneObject(w[0]); MoveObject(o, room); Write("SPAWN ok\n"); return true; }
            case "slay": { var c = Present(w[0], room); if (c == null) { Write("SLAY none\n"); return true; } c.Call("Die", me); Write("SLAY ok\n"); return true; }
            case "tele": { MoveObject(me, LoadObject(w[0])); Write("TELE ok\n"); return true; }
            case "givetorch": { MoveObject(CloneObject("/domains/ltest/torch"), me); Write("TORCH ok\n"); return true; }
            case "tag":
            {
                var c = Present(w[0], room);
                Write("TAG " + (c == null ? "none" : c.Call<bool>("HasTag", w[1]).ToString()) + "\n");
                return true;
            }
            case "lampstate":
            {
                var c = Present(w[0], room);
                var lamp = c == null ? null : Present("lamp", c);
                Write("LAMP " + (c == null ? "nobearer" : lamp == null ? "nolamp" : lamp.Call<bool>("QueryLit") ? "lit" : "out") + "\n");
                return true;
            }
            case "carries": Write("CARRIES " + light.Call<bool>("QueryCarriesLight", me) + "\n"); return true;
            case "wetnow": Write("WET " + room.Call<bool>("QueryWet") + "\n"); return true;
        }
        return false;
    }
}
'''

LAMP = r'''// @inherit /std/light_source
public class LtLamp : LightSource
{
    public override void Create()
    {
        Name = "lamp"; Ids.Add("lamp"); ShortDesc = "a hooded lamp"; LongDesc = "A hooded lamp.";
        LightValue = 2; Capacity = 3600; Noun = "lantern"; Lantern = true; Value = 0;
    }
}
'''

TORCH = r'''// @inherit /std/light_source
public class LtTorch : LightSource
{
    public override void Create()
    {
        Name = "torch"; Ids.Add("torch"); ShortDesc = "a torch"; LongDesc = "A torch.";
        LightValue = 1; Capacity = 600; Noun = "torch"; Value = 0;
    }
}
'''

BEARER = r'''// @inherit /std/monster
public class LtBearer : Monster
{
    private ObjectRef? lamp;
    private bool watching;
    public override void Create()
    {
        Name = "Bearer"; Ids.Add("bearer"); ShortDesc = "a bearer"; LongDesc = "A creature that carries a lamp.";
        Level = 3; MaxVitality = 30; DamageMin = 1; DamageMax = 1; ToHit = -40; XpValue = 0; Aggressive = false; BaseReaction = 6.0;
        Tags.Add("human"); Tags.Add("melee"); Tags.Add("blunt"); Tags.Add("club");
        lamp = CloneObject("/domains/ltest/lamp");
        MoveObject(lamp, Self);
        lamp.Call("Consume", Self);
    }
    protected override void Noticed(ObjectRef other)
    {
        base.Noticed(other);
        if (lamp == null || !lamp.IsAlive || !Interactive(other)) return;
        if (!LoadObject("/secure/light").Call<bool>("QueryCarriesLight", other) || !lamp.Call<bool>("QueryLit")) return;
        CallOut(() => { if (lamp != null && lamp.IsAlive) lamp.Call("Douse", Self); Watch(); }, 1);
    }
    public override void Die(ObjectRef? killer)
    {
        // what a creature's contents do at death: they fall into the room, lit as they were, so a creature that must not leave its light puts it out
        if (lamp != null && lamp.IsAlive) lamp.Call("Douse", Self);
        base.Die(killer);
    }
    private void Watch()
    {
        if (watching) return;
        watching = true;
        CallOut(Relight, 3);
    }
    private void Relight()
    {
        watching = false;
        if (lamp == null || !lamp.IsAlive || Environment() == null) return;
        foreach (var who in AllInventory(Environment()!))
            if (Interactive(who) && LoadObject("/secure/light").Call<bool>("QueryCarriesLight", who)) { Watch(); return; }
        lamp.Call("Consume", Self);
    }
}
'''


def creature(cls, ident, flags=""):
    return f"""// @inherit /std/monster
public class {cls} : Monster
{{
    public override void Create()
    {{
        Name = "{ident.title()}"; Ids.Add("{ident}"); ShortDesc = "a {ident}"; LongDesc = "A creature made for the light test.";
        Level = 3; MaxVitality = 1000; DamageMin = 1; DamageMax = 1; ToHit = -40; XpValue = 0; Aggressive = false; BaseReaction = 6.0;
        Tags.Add("beast"); Tags.Add("melee"); Tags.Add("piercing"); Tags.Add("bite");
        {flags}
    }}
}}
"""


def room(cls, short, exits, body="", extra=""):
    ex = "".join(f'        Exits["{d}"] = "{p}";\n' for d, p in exits.items())
    return f"""// @inherit /std/room
public class {cls} : Room
{{
    public override void Create()
    {{
        ShortDesc = "{short}";
        LongDesc = "A room made for the light test.";
        ResetSeconds = 3000;
{ex}{body}    }}
{extra}}}
"""


def test_files():
    f = {T + "probe": PROBE, T + "lamp": LAMP, T + "torch": TORCH, T + "bearer": BEARER}
    f[T + "sees"] = creature("LtSees", "sees")
    f[T + "blind"] = creature("LtBlind", "blind", "DarkSight = false;")
    f[T + "feels"] = creature("LtFeels", "feels", "Feel = true;")
    f[T + "den"] = room("LtDen", "The Den", {"out": T + "lit"}, '        Light = LightBlack;\n        DarkDesc = "Dark.";\n')
    f[T + "dark"] = room("LtDark", "The Dark Room", {"out": T + "lit"}, '        Light = LightDark;\n        DarkDesc = "Dark.";\n')
    f[T + "wet"] = room("LtWet", "The Wet Room", {"out": T + "lit"}, "        Wet = true;\n")
    f[T + "lit"] = room("LtLit", "The Lit Room", {"den": T + "den", "dark": T + "dark", "wet": T + "wet"}, "",
                        a.HALL_INIT.replace("/domains/ranktest/probe", T + "probe"))
    return f


def val(out, tag):
    m = re.search(tag + r" (\S+)", out)
    return m.group(1) if m else out


def wait_carries(c, want="True", limit=10.0):
    """Lighting a light is an action with a delay: wait until the wizard carries a lit light (or not)."""
    end = time.time() + limit
    while time.time() < end:
        if val(c.command("carries"), "CARRIES") == want:
            return
        time.sleep(0.4)


def level(c):
    time.sleep(0.6)  # the register keeps a computed level for 400 ms
    return val(c.command("lvl"), "LVL")


def run(work, mudlib):
    w = h.Client("ltwiz")
    w.read_until("> ")
    check("the secret makes the first wizard", w.command("promote " + h.SECRET), "level 10 wizard")
    a.drain(w, 0.4)
    w.command("down")
    a.drain(w, 0.5)

    # 1. the tag
    for n in ("feels", "sees", "blind"):
        w.command("spawn " + T + n)
    check("Feel gives the tag feel", val(w.command("tag feels feel"), "TAG"), "True")
    check("a creature without Feel has no such tag", val(w.command("tag sees feel"), "TAG"), "False")
    check("Feel leaves DarkSight alone (it still sees in the dark)", val(w.command("tag feels darksight"), "TAG"), "True")
    check("DarkSight = false still removes darksight", val(w.command("tag blind darksight"), "TAG"), "False")

    # 2. the notice adjustment
    def adj(name):
        return val(w.command("adj " + name), "ADJ")

    time.sleep(0.5)
    check("lit room, no light: sees 0", adj("sees"), "0")
    check("lit room, no light: feels 0", adj("feels"), "0")
    w.command("givetorch")
    check("the torch is lit", w.command("light torch"), "light")
    wait_carries(w)
    time.sleep(0.6)
    check("carrying a lit torch in a lit room: sees +20", adj("sees"), "20")
    check("carrying a lit torch in a lit room: feels 0", adj("feels"), "0")
    w.command("extinguish torch")
    wait_carries(w, "False")
    time.sleep(0.3)
    # the dark room (-1): no light, then a lit torch makes it dim (0): -10 for any creature, +20 for the beacon
    # the pitch-black room (-2): no light, then a lit torch makes it dark still (-1): -15 or -25, +20 for the beacon
    rows = (("dark", "a dark room (-1)", {"sees": "-15", "blind": "-25", "feels": "0"}, {"sees": "10", "blind": "10", "feels": "0"}),
            ("den", "a pitch-black room (-2)", {"sees": "-15", "blind": "-25", "feels": "0"}, {"sees": "5", "blind": "-5", "feels": "0"}))
    for room_name, label, bare, with_torch in rows:
        w.command("tele " + T + room_name)
        a.drain(w, 0.3)
        for n in ("sees", "blind", "feels"):
            w.command("spawn " + T + n)
        time.sleep(0.6)
        for n, v in bare.items():
            check(f"{label}, no light: {n} {v}", adj(n), v)
        w.command("light torch")
        wait_carries(w)
        time.sleep(0.6)
        for n, v in with_torch.items():
            check(f"{label}, with a lit torch: {n} {v}", adj(n), v)
        w.command("extinguish torch")
        wait_carries(w, "False")
    a.drain(w, 0.3)

    # 3. a creature that carries a light
    w.command("tele " + T + "lit")
    a.drain(w, 0.3)
    w.command("tele " + T + "den")
    a.drain(w, 0.3)
    for n in ("sees", "blind", "feels"):
        w.command("slay " + n)
    w.command("spawn " + T + "bearer")
    time.sleep(0.3)
    check("the den is dim with the bearer's lamp (pitch black -2, lamp +2)", level(w), "0")
    check("the bearer's lamp is lit", val(w.command("lampstate bearer"), "LAMP"), "lit")
    w.command("light torch")
    wait_carries(w)
    w.command("tele " + T + "lit")
    a.drain(w, 0.3)
    w.command("tele " + T + "den")
    a.drain(w, 0.3)
    time.sleep(1.6)
    check("the bearer puts its lamp out for a character who arrives with a lit light", val(w.command("lampstate bearer"), "LAMP"), "out")
    check("the room is then darker than with its own lamp: -2 + torch 1 = -1", level(w), "-1")
    w.command("extinguish torch")
    wait_carries(w, "False")
    time.sleep(4.5)
    check("with nobody carrying a light, it lights its lamp again", val(w.command("lampstate bearer"), "LAMP"), "lit")
    check("the room is dim again", level(w), "0")
    check("the bearer dies", w.command("slay bearer"), "SLAY ok")
    time.sleep(0.8)
    check("when the bearer that puts its lamp out at death dies, the lamp it drops is out: the room is pitch black again", level(w), "-2")

    # 4. water
    w.command("tele " + T + "lit")
    a.drain(w, 0.3)
    w.command("light torch")
    wait_carries(w)
    w.command("tele " + T + "wet")
    a.drain(w, 0.3)
    check("it is a wet room", val(w.command("wetnow"), "WET"), "True")
    check("a lit light that is carried into a wet room stays lit", val(w.command("carries"), "CARRIES"), "True")
    out = w.command("drop torch")
    time.sleep(0.4)
    check("a lit light that is dropped in a wet room goes out", out, "hisses out")
    return w


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-ltest-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "ltest"), exist_ok=True)
    for path, source in test_files().items():
        h.write(mudlib, path, source)
    h.edit(mudlib, "/domains/town/square", 'Exits["north"]', f'Exits["down"] = "{T}lit";\n        Exits["north"]')
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        w = run(work, mudlib)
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
