#!/usr/bin/env python3
"""Effects that tick: Living.AddTickEffect (damage and healing over time; docs/BUILDING.md, "Effects that tick"), and the one healing slot that crafted
food (/std/crafted) shares with a skill's healing.

Starts the driver on a temporary copy of the mudlib with fixtures of its own (a calling with reactions that place a burn, a poison with its own wording, a
healing and a second healing, a scalding of oneself, a burn that a player tries to put on another player; creatures with armour 100; one that dies of a
burn; a salve of crafted food; a Safe room; a creature that burns a player; a wizard's object).
Checks: damage every tick for the whole duration with armour not applied; the dealer's verbose note; a new effect with the same id replaces the old
(the clock restarts); two ids run together; the one who placed a burn is credited with the kill and its experience; healing every tick; healing of a
skill and of crafted food in one slot (the later replaces the earlier, in either order) and the food's lines unchanged; a damage tick is skipped in a Safe
room; a creature's burn on a player; a player's burn on another player refused; a wizard's object refused; the numbers out of range refused.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5800 python3 tests/tick_test.py
"""
import os
import re
import sys

os.environ.setdefault("LESMUDOS_TEST_PORT", "5800")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402


def tick_skill(cls, title, command, target, call, line):
    """A reaction (instant, a 3 s wait) that places a ticking effect: `call` is the C# call on the bearer `who`."""
    return k.skill(cls, title, command, f'''        Summary = "{title}."; Reaction = true; Target = "{target}"; Effect("wait", 3);''', f'''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {{
        var who = target ?? user;
        var ok = {call};
        TellObject(user, ok ? "{line}\\n" : "REFUSED {title}\\n");
    }}
''')


BURN = tick_skill("TkBurnSkill", "Burn", "burn", "friend", 'who.Call<bool>("AddTickEffect", "burn", "Burn", 12, 2, -3, user)', "You set it burning.")
POISON = tick_skill("TkPoisonSkill", "Poison", "poison", "friend", 'who.Call<bool>("AddTickEffect", "poison", "Poison", 6, 2, -2, user, "{name} gnaws at you for {amount}.")', "You poison it.")
HEX = tick_skill("TkHexSkill", "Hex", "hex", "friend", 'who.Call<bool>("AddTickEffect", "hex", "Hex", 6, 2, -2, user)', "You hex it.")
SCALD = tick_skill("TkScaldSkill", "Scald", "scald", "none", 'user.Call<bool>("AddTickEffect", "scald", "Scald", 6, 2, -3, null)', "You scald yourself.")
SCALD_LONG = tick_skill("TkScaldLongSkill", "Sear", "sear", "none", 'user.Call<bool>("AddTickEffect", "sear", "Sear", 12, 2, -3, null)', "You sear yourself.")
REGEN = tick_skill("TkRegenSkill", "Regeneration", "regen", "none", 'user.Call<bool>("AddTickEffect", "regen", "Regeneration", 12, 3, 2, user)', "You begin to regenerate.")
MEND = tick_skill("TkMendSkill", "Mending", "mend", "none", 'user.Call<bool>("AddTickEffect", "mend", "Mending", 9, 3, 4, user, "{name} knits you: {amount}.")', "You begin to mend.")
BAD = tick_skill("TkBadSkill", "Bad", "bad", "none", 'user.Call<bool>("AddTickEffect", "bad", "Bad", 3, 5, -1, null) || user.Call<bool>("AddTickEffect", "bad", "Bad", 10, 2, 0, null) || user.Call<bool>("AddTickEffect", "bad", "Bad", 10, 0, 1, null) || user.Call<bool>("AddTickEffect", "bad", "Bad", 100000, 1, 1, null)', "WRONGLY accepted")
CALLING = k.calling("TkFighterClass", "fighter", skills=("tk_burn", "tk_poison", "tk_hex", "tk_scald", "tk_sear", "tk_regen", "tk_mend", "tk_bad"))

SALVE = """// @inherit /std/crafted
public class TkSalve : Crafted
{
    public override void Create()
    {
        Name = "Salve"; Ids.Add("salve"); ShortDesc = "a pot of salve"; LongDesc = "Made for the tick test.";
        UseVerb = "drink"; HealPerTick = 2; Ticks = 3; TickSeconds = 2; Stackable = false; Value = 1;
    }
}
"""
HALL_EXIT = k.HALL.replace('LongDesc = "A room made for a skill test.";', 'LongDesc = "A room made for a skill test."; Exits["east"] = "/domains/sktest/sanct";')
SANCT = """// @inherit /std/room
public class SkSanct : Room
{
    public override void Create()
    {
        ShortDesc = "The Sanctuary"; LongDesc = "A calm room made for a skill test."; Safe = true; ResetSeconds = 3000;
        Exits["west"] = "/domains/sktest/hall";
    }
}
"""
REACTOR = k.monster("TkReactor", "reactor", extra="ToHit = 60;", body='''
    public string TestUse(string args)
    {
        var w = args.Split(' ');
        var target = AllInventory(Environment()).FirstOrDefault(o => o.IsAlive && o.Call<bool>("IsPlayerCharacter") && (o.Call<string>("QueryName") ?? "").ToLowerInvariant() == w[1]);
        if (target == null) return "no target";
        return target.Call<bool>("AddTickEffect", "sting", "Sting", 6, 2, -2, Self) ? "ok" : "refused";
    }
''')
PROBE = r"""// @inherit /std/thing
public class TkProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("tkuse", a => { var who = ThisPlayer(); if (who == null || who.Call<int>("QueryWizLevel") < 10) return false;
        var r = AllInventory(Environment(who)).FirstOrDefault(o => o.IsAlive && o.ProgramPath == "/domains/sktest/reactor");
        Write("USE " + (r == null ? "none" : r.Call<string>("TestUse", a.Trim())) + "\n"); return true; }); }
}
"""
PRANK = r"""// @inherit /std/thing
public class WrenPrank : Thing
{
    public override void Create() { Name = "Prank"; Ids.Add("prank"); }
    public override void Init() { AddAction("prank", Try); }
    private bool Try(string args)
    {
        var p = Present("wren", Environment(Self));
        if (p == null) { Write("PRANK no player\n"); return true; }
        Write("PRANK tick " + p.Call<bool>("AddTickEffect", "pest", "Pest", 10, 2, -3, Self) + "\n");
        Write("PRANK heal " + p.Call<bool>("AddTickEffect", "pest", "Pest", 10, 2, 3, null) + "\n");
        return true;
    }
}
"""


def vit(c, name):
    m = re.search(r"Vitality (\d+)/(\d+)", c.command("stat " + name))
    return int(m.group(1)) if m else -1


def xp_of(c):
    return t.number(r"Experience (\d+)", c.command("score"))


def effects_of(c, name):
    m = re.search(r"Effects: ([^\n]*)", c.command("stat " + name))
    return m.group(1) if m else ""


def main():
    run = k.Run("tick")
    run.write("/classes/tkfighter", CALLING)
    for name, src in (("tk_burn", BURN), ("tk_poison", POISON), ("tk_hex", HEX), ("tk_scald", SCALD), ("tk_sear", SCALD_LONG), ("tk_regen", REGEN), ("tk_mend", MEND), ("tk_bad", BAD)):
        run.write("/skills/" + name, src)
    run.write(D + "hall", HALL_EXIT)
    run.write(D + "sanct", SANCT)
    run.write(D + "sturdy", k.monster("TkSturdy", "sturdy", extra="Armor = 100; NoRecovery = true;"))
    run.write(D + "tiny", k.monster("TkTiny", "tiny", vitality=8, extra="XpValue = 50; NoRecovery = true;"))
    run.write(D + "salve", SALVE)
    run.write(D + "reactor", REACTOR)
    run.write(D + "probe", PROBE)
    run.write("/wiz/wren/prank", PRANK)
    try:
        chief = run.start()
        chief.command("clone " + D + "probe")
        alice = run.bring("alice", "tkfighter")
        check("setup: Alice is a Fighter", alice.command("skills"), "burn", "regen")
        alice.command("verbose on")
        bert = run.bring("bert", "tkfighter")
        t.quiet(alice, 0.5)

        # ================================================================ damage every tick; armour not applied
        chief.command("clone " + D + "sturdy")
        out = alice.command("burn sturdy")
        check("burn: the skill places it", out, "You set it burning.")
        check("burn: the creature carries it (stat)", effects_of(chief, "sturdy"), "Burn (")
        out = t.quiet(alice, 13.5)
        notes = re.findall(r"\(\+3 damage\)", out)
        check("burn: six ticks in twelve seconds, each 3 although the creature's armour is 100 (the dealer's verbose note)", f"{len(notes)}", "6")
        check("burn: the whole 18 was lost", f"{vit(chief, 'sturdy')}", "482")
        check("burn: and the effect is gone", effects_of(chief, "sturdy"), absent=("Burn",))
        t.quiet(alice, 0.5)

        # ================================================================ a new one replaces the old; another id runs alongside
        out = alice.command("burn sturdy")
        t.quiet(alice, 5.0)       # two ticks (4 s) are done: 6 more are lost
        v = vit(chief, "sturdy")
        check("replace: two ticks of the first burn were taken (6)", f"{v}", "476")
        out = alice.command("burn sturdy")
        check("replace: a second burn by the same id is accepted", out, "You set it burning.")
        left = re.search(r"Burn \((\d+) s\)", effects_of(chief, "sturdy"))
        check("replace: the clock restarted (about 12 s left, not 7)", f"{left is not None and int(left.group(1)) >= 11}", "True")
        check("replace: and there is one Burn, not two", f"{effects_of(chief, 'sturdy').count('Burn')}", "1")
        t.quiet(alice, 3.0)
        out = alice.command("poison sturdy")
        check("two: a different id runs together with it", out, "You poison it.")
        eff = effects_of(chief, "sturdy")
        check("two: both are on the creature", eff, "Burn (", "Poison (")
        out = t.quiet(alice, 13.0)
        check("replace: after the second cast the burn gave its 6 ticks of 3 in all, not more (five of them are read here; the first one's remaining ticks never came)", f"{len(re.findall(r'[(][+]3 damage[)]', out))}", "5")
        check("two: and the poison its 3 ticks of 2, on its own clock", f"{len(re.findall(r'[(][+]2 damage[)]', out))}", "3")
        chief.command("slay sturdy")
        t.quiet(alice, 1.0)

        # ================================================================ the killer is credited
        chief.command("clone " + D + "tiny")
        xp0 = xp_of(alice)
        out = alice.command("burn tiny") + t.quiet(alice, 8.5)
        check("kill: three ticks of 3 kill a creature of 8 Vitality", out, "dies")
        check("kill: the one who placed the burn is credited with the experience", out, "You gain")
        check("kill: and the experience is in the score", f"{(xp_of(alice) or 0) > (xp0 or 0)}", "True")

        # ================================================================ the wording
        chief.command("clone " + D + "sturdy")
        t.drain(alice, 0.3)
        out = alice.command("poison sturdy")
        check("words: nothing is told to the one who placed it but its own line and the damage note", out, "You poison it.")
        chief.command("slay sturdy")
        t.quiet(alice, 1.0)

        # ================================================================ a creature's burn on a player; a player's burn on a player
        chief.command("clone " + D + "reactor")
        t.drain(alice, 0.3)
        v0 = k.vitality(alice)
        out = chief.command("tkuse go alice")
        check("creature: a creature places a burn on a player", out, "USE ok")
        out = t.quiet(alice, 7.0)
        check("creature: the player reads the default line at each tick", f"{len(re.findall(r'Sting hurts you[.]', out))}", "3")
        check("creature: and (verbose) the damage note", out, "(-2 damage)")
        check("creature: 6 Vitality lost", f"{v0 - k.vitality(alice) >= 5}", "True")
        chief.command("slay reactor")
        out = alice.command("hex bert")
        check("pvp: a player's damage over time on another player is refused", out, "REFUSED Hex")
        t.quiet(bert, 3.0)
        check("pvp: and Bert is unhurt", effects_of(chief, "bert"), absent=("Hex",))

        # ================================================================ healing over time; the one slot
        t.quiet(alice, 3.5)
        chief.command("restore alice")
        alice.command("sear")
        out = t.quiet(alice, 13.5)
        check("heal: a searing of oneself (placed with no one credited) takes 3 a tick, six times", f"{len(re.findall(r'Sear hurts you', out))}", "6")
        hurt = k.vitality(alice)
        check("heal: she is hurt", f"{hurt <= 14}", "True")
        out = alice.command("regen")
        check("heal: a healing effect starts", out, "You begin to regenerate.")
        t.quiet(alice, 3.5)
        out = alice.command("mend")
        check("heal: and a second one (another id) replaces it", out, "You begin to mend.")
        sc = alice.command("score")
        check("heal: only the second is on her (one healing slot)", sc, "Mending", absent=("Regeneration",))
        out = t.quiet(alice, 9.8)
        check("heal: it heals each tick with its own wording", f"{len(re.findall(r'Mending knits you: 4[.]', out))}", "3")
        check("heal: and nothing of the replaced one happened after", out, absent=("Regeneration",))
        check("heal: Vitality came back", f"{k.vitality(alice) > hurt}", "True")

        # ---- crafted food shares the slot, in both orders; its lines are as they were
        t.quiet(alice, 3.0)
        chief.command("restore alice")
        alice.command("sear")
        t.quiet(alice, 13.5)
        chief.command("clone " + D + "salve")
        chief.command("drop salve")
        alice.command("get salve")
        out = alice.command("mend")
        out = alice.command("drink salve")
        check("food: the line when it is taken is unchanged", out, "Warmth spreads through you: you will recover 2 Vitality every 2 seconds, 3 times.")
        sc = alice.command("score")
        check("food: the salve replaced the mending", sc, "Salve", absent=("Mending",))
        out = t.quiet(alice, 7.0)
        check("food: three ticks, each in the food's own words", f"{len(re.findall(r'Salve soothes you[.] [(][+]2 Vitality[)]', out))}", "3")
        chief.command("clone " + D + "salve")
        chief.command("drop salve")
        alice.command("get salve")
        t.quiet(alice, 3.0)
        chief.command("restore alice")
        alice.command("sear")
        t.quiet(alice, 13.5)
        alice.command("regen")
        t.quiet(alice, 3.5)
        alice.command("drink salve")
        check("food: and a healing skill replaces food too (in the other order)", alice.command("score"), "Salve", absent=("Regeneration",))
        t.quiet(alice, 7.0)

        # ================================================================ no damage in a Safe room
        t.quiet(alice, 3.0)
        chief.command("restore alice")
        alice.command("sear")
        alice.command("east")
        check("safe: she is in the Sanctuary", alice.command("look"), "The Sanctuary")
        v1 = k.vitality(alice)
        out = t.quiet(alice, 13.5)
        check("safe: no tick hurt her there", out, absent=("Sear hurts you",))
        check("safe: and her Vitality did not fall", f"{k.vitality(alice) >= v1}", "True")
        alice.command("west")

        # ================================================================ numbers out of range; a wizard's object
        t.quiet(alice, 3.0)
        out = alice.command("bad")
        check("range: a tick longer than the effect, no amount, no interval and too long are all refused", out, "REFUSED Bad", absent=("WRONGLY",))
        wren = run.bring("wren", "tkfighter")
        check("sandbox: wren becomes a level 1 wizard", chief.command("promote wren 1"), "is now wizard level 1")
        check("sandbox: she steps into her workshop", wren.command("goto /wiz/wren/lab"), "Wren's Lab")
        check("sandbox: and clones her object there", wren.command("clone /wiz/wren/prank"), "Cloned /wiz/wren/prank")
        out = wren.command("prank")
        check("sandbox: her object can place neither a burn nor a healing on a player", out, "PRANK tick False", "PRANK heal False")
        check("sandbox: and nothing is on Wren", effects_of(chief, "wren"), absent=("Pest",))
    except BaseException:
        run.abort()
        raise
    run.finish("tick")


if __name__ == "__main__":
    main()
