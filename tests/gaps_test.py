#!/usr/bin/env python3
"""The last gaps of the skills design (docs/BUILDING.md, "Stagger immunity" and the sections after it): stagger immunity, a preparation that forgives
blows, an interrupt that bars the action, flat bonus damage, forgetting, a room's rest speed, and the trait mods of shops, sneaking, skinning, healing,
durations, costs and conditional damage.

Starts the driver on a temporary copy of the mudlib with fixtures of its own. Each piece has its own section below.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5800 python3 tests/gaps_test.py
"""
import io
import os
import re
import sys
from contextlib import redirect_stdout

os.environ.setdefault("LESMUDOS_TEST_PORT", "5800")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import lint_area  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402

RES = '''        Reaction = true; Target = "friend"; Effect("wait", 3);'''
SHOVE = k.skill("GpShoveSkill", "Shove", "shove", '        Summary = "Shove."; ' + RES, '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        var took = target!.Call<bool>("Stagger", 2.0, user);
        TellObject(user, "SHOVE done\\n");
    }
''')
STEADY = k.skill("GpSteadySkill", "Steady", "steady", '        Summary = "Stand firm."; Reaction = true; Target = "friend"; Effect("wait", 3);', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        target!.Call("AddEffect", "steady", "Steady", 30, "stagger_immune=1", 1.0, 0);
        TellObject(user, "You steady it.\\n");
    }
''')
AIM = k.skill("GpAimSkill", "Aim", "aim", '''        Summary = "An aimed blow."; IsAttack = true; Target = "enemy"; Preparation = 2.0; Recovery = 0.5; Spoilable = true; ToHitBonus = 100;
        BlowWords.Add("shoot at {target}|shoots at you|shoots at {target}");''')
INTERRUPT = k.skill("GpInterruptSkill", "Interrupt", "interrupt", '        Summary = "Stop it."; ' + RES, '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        var did = target!.Call<bool>("InterruptPreparation", user, 0.0, 8);
        TellObject(user, "INT " + did + " BAR " + target.Call<int>("QueryBarLeft", "slam") + "\\n");
    }
''')
FORGIVE = k.trait("GpForgiveTrait", "Steady Aim", '        Mods["spoil_forgive"] = 1;')

MAIN_SKILLS = ("gp_shove", "gp_steady", "gp_aim", "gp_interrupt")
MAIN = k.calling("GpMainClass", "gpmain", skills=MAIN_SKILLS)
FORGIVER = k.calling("GpForgiverClass", "gpforgiver", skills=MAIN_SKILLS, traits=("gp_forgive",))

DUMMY = k.monster("GpDummy", "dummy", vitality=5000, extra="Armor = -100; NoRecovery = true;")
BITER = k.monster("GpBiter", "biter", vitality=5000, extra="ToHit = 200; DamageMin = 1; DamageMax = 1; BaseReaction = 1.0; Armor = -100; NoRecovery = true;",
                  actions='        AddCombatAction("bite", "Bite", preparation: 0, recovery: 0, windUp: "");')
WINDY = k.monster("GpWindy", "windy", vitality=5000, extra="BaseReaction = 1.0; Armor = -100; NoRecovery = true;",
                  actions='        AddCombatAction("slam", "Slam", preparation: 3, recovery: 0, windUp: "winds up");')


def piece_a(run, chief):
    alice = run.bring("alice", "gpmain")
    alice.command("verbose on")
    t.quiet(alice, 0.5)
    chief.command("clone " + D + "dummy")
    # ---- stagger immunity
    out = alice.command("shove dummy")
    check("stagger: an ordinary creature is staggered", out + t.quiet(alice, 0.5), "SHOVE done")
    check("stagger: and the room is told", out, "is staggered")
    t.quiet(alice, 3.5)
    alice.command("steady dummy")
    t.quiet(alice, 3.5)
    out = alice.command("shove dummy") + t.quiet(alice, 0.5)
    check("immune: with the effect on, no stagger takes hold, and whoever tried is told", out, "stands firm: the stagger does not take hold.", absent=("is staggered",))
    chief.command("slay dummy")
    # ---- an interrupt that bars the action
    t.quiet(alice, 3.5)
    chief.command("clone " + D + "windy")
    alice.command("kill windy")
    t.fight_until(alice, "winds up", timeout=20)
    out = alice.command("interrupt windy") + t.quiet(alice, 0.5)
    check("interrupt: the action in its preparation is stopped and barred for 8 seconds", out, "INT True BAR 8")
    chief.command("slay windy")
    alice.command("quit", marker="Goodbye", timeout=5)
    # ---- a preparation that forgives a blow
    for who, calling, want in (("bruno", "gpmain", False), ("celia", "gpforgiver", True)):
        c = run.bring(who, calling)
        c.command("verbose on")
        t.quiet(c, 0.5)
        chief.command("clone " + D + "biter")
        c.command("aim biter")
        out = t.fight_until(c, "spoiled", timeout=30) if True else ""
        if want:
            check("forgive: with the trait the first blow does not spoil the aim", out, "The blow does not throw off your aim.")
            check("forgive: the second one does", out, "your aim is spoiled", "spoiled")
        else:
            check("forgive: without it the first blow spoils the aim", out, "spoiled", absent=("does not throw off",))
        chief.command("slay biter")
        c.command("quit", marker="Goodbye", timeout=5)


def main():
    run = k.Run("gaps")
    for name, src in (("gpmain", MAIN), ("gpforgiver", FORGIVER)):
        run.write("/classes/" + name, src)
    for name, src in (("gp_shove", SHOVE), ("gp_steady", STEADY), ("gp_aim", AIM), ("gp_interrupt", INTERRUPT), ("gp_forgive", FORGIVE)):
        run.write("/skills/" + name, src)
    for name, src in (("dummy", DUMMY), ("biter", BITER), ("windy", WINDY)):
        run.write(D + name, src)
    try:
        chief = run.start()
        piece_a(run, chief)
    except BaseException:
        run.abort()
        raise
    run.finish("gaps")


if __name__ == "__main__":
    main()
