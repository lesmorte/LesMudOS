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
from skillconds_test import SNEAK  # noqa: E402
import gaps_trade as g  # noqa: E402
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

STRIKE = k.skill("GpStrikeSkill", "Strike", "strike", '''        Summary = "A blow with a flat bonus."; IsAttack = true; Reaction = true; Target = "enemy"; ToHitBonus = 100; Effect("wait", 3);
        BonusDamage = 40; BonusElement = "holy"; BonusTag = "beast"; BonusVsAmount = 80;
        BlowWords.Add("strike at {target}|strikes at you|strikes at {target}");''')
PLAIN = k.skill("GpPlainSkill", "Plain", "plain", '''        Summary = "A plain blow."; IsAttack = true; Reaction = true; Target = "enemy"; ToHitBonus = 100; Effect("wait", 3);
        BlowWords.Add("hit at {target}|hits at you|hits at {target}");''')
SURGE = k.skill("GpSurgeSkill", "Surge", "surge", '        Summary = "A surge."; Reaction = true; Target = "none"; Effect("wait", 3);', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        user.Call("AddEffect", "surge", "Surge", 30, "tohit=0", 1.0, 0);
        TellObject(user, "You surge.\\n");
    }
''')
VANISH = k.skill("GpVanishSkill", "Vanish", "vanish", '        Summary = "Slip away."; Reaction = true; Target = "none"; Effect("wait", 3);', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        var gone = user.Call<List<ObjectRef>>("SlipAway");
        TellObject(user, "VANISH " + (gone?.Count ?? -1) + "\\n");
    }
''')
SURGER = k.trait("GpSurgerTrait", "Surger", '        Mods["damage_while_surge"] = 30;')
PROBE = """// @inherit /std/thing
public class GpProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override void Init()
    {
        AddAction("gprolls", a => { var who = ThisPlayer(); if (who == null || who.Call<int>("QueryWizLevel") < 10) return false;
            Write("ROLLS " + LoadObject("/secure/sneak").Call<bool>("SetTestRolls", a.Trim()) + "\\n"); return true; });
    }
}
"""
EXERT = k.skill("GpExertSkill", "Exert", "exert", '        Summary = "Spend yourself."; Target = "none"; EnduranceCost = 60; Preparation = 0; Recovery = 0;', '''    public override void Resolve(ObjectRef user, ObjectRef? target) { TellObject(user, "You exert yourself.\\n"); }
''')
CAMPER = """// @inherit /std/thing
public class GpCamper : Thing
{
    public override void Create() { Name = "Camper"; Ids.Add("camper"); }
    public override void Init()
    {
        AddAction("gpcamp", a => { var w = a.Trim().Split(' ');
            Write("CAMP " + Environment(Self)!.Call<bool>("SetRestBoost", double.Parse(w[0]), int.Parse(w[1])) + "\\n"); return true; });
    }
}
"""
FEEL = '''    protected override void OnDamaged(int applied, string kind, ObjectRef? from)
    {
        foreach (var u in Users().Where(u => Environment(u) == Environment())) TellObject(u, $"FELT {applied} {(kind == "" ? "none" : kind)}\\n");
    }
'''
MAIN_SKILLS = ("gp_shove", "gp_steady", "gp_aim", "gp_interrupt", "gp_strike", "gp_plain", "gp_surge", "gp_vanish", "gp_exert", "gp_mend", "gp_ward", "gp_costly")
MAIN = k.calling("GpMainClass", "gpmain", skills=MAIN_SKILLS)
FORGIVER = k.calling("GpForgiverClass", "gpforgiver", skills=MAIN_SKILLS, traits=("gp_forgive",))
PLAINC = k.calling("GpPlainClass", "gpplain", skills=MAIN_SKILLS + ("sneak",), extra='Kit.Add("/domains/sktest/maul");')
KNACKC = k.calling("GpKnackClass", "gpknack", skills=MAIN_SKILLS + ("sneak",), traits=("gp_knack",), extra='Kit.Add("/domains/sktest/maul");')
SNEAK3 = SNEAK.replace("QueryRoomCostAt(int rank) => 1", "QueryRoomCostAt(int rank) => 3")
SURGING = k.calling("GpSurgingClass", "gpsurging", skills=MAIN_SKILLS, traits=("gp_surger",))

DUMMY = k.monster("GpDummy", "dummy", vitality=5000, extra="Armor = -100; NoRecovery = true;")
BITER = k.monster("GpBiter", "biter", vitality=5000, extra="ToHit = 200; DamageMin = 1; DamageMax = 1; BaseReaction = 1.0; Armor = -100; NoRecovery = true;",
                  actions='        AddCombatAction("bite", "Bite", preparation: 0, recovery: 0, windUp: "");')
FELDUMMY = k.monster("GpFelDummy", "feldummy", vitality=5000, extra="Armor = -100; NoRecovery = true;", body=FEEL)
FELBEAST = k.monster("GpFelBeast", "felbeast", vitality=5000, extra='Armor = -100; NoRecovery = true; Tags.Add("beast");', body=FEEL)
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


def felt(text):
    return [(int(a), b) for a, b in re.findall(r"FELT (\d+) (\w+)", text)]


def piece_b(run, chief):
    chief.command("clone " + D + "probe")
    alice = run.bring("dora", "gpsurging")
    alice.command("verbose on")
    t.quiet(alice, 0.5)
    for ident in ("feldummy", "felbeast"):
        chief.command("clone " + D + ident)
    # ---- flat bonus damage, its element, another amount against a tag
    out = alice.command("strike feldummy") + t.quiet(alice, 7.0)
    plain = felt(out)
    check("bonus: a blow with a fixed bonus of 40 (the fists do 2 to 5)", f"{plain and 42 <= plain[0][0] <= 70}", "True")
    check("bonus: and carries its own element as the damage's kind", f"{plain[0][1]}", "holy")
    t.quiet(alice, 3.5)
    out = alice.command("strike felbeast") + t.quiet(alice, 0.5)
    vs = felt(out)
    check("bonus: against a target with the tag the other amount (80) replaces it", f"{vs and 82 <= vs[0][0] <= 130}", "True")
    t.quiet(alice, 3.5)
    out = alice.command("plain feldummy") + t.quiet(alice, 5.0)
    base = felt(out)
    check("bonus: a skill with none does the weapon's damage and no kind", f"{base and base[0][0] <= 8}", "True")
    # ---- extra damage while a named effect is on the user
    t.quiet(alice, 3.5)
    alice.command("surge")
    t.quiet(alice, 5.0)
    out = alice.command("plain feldummy") + t.quiet(alice, 5.0)
    on = felt(out)
    check("while: with the named effect on, a trait adds 30 to the blow", f"{on and 32 <= on[0][0] <= 60}", "True")
    for ident in ("feldummy", "felbeast"):
        chief.command("slay " + ident)
    # ---- forgetting
    t.quiet(alice, 3.5)
    check("forget: the dice are fixed so that nothing notices", chief.command("gprolls notice:99.9"), "ROLLS True")
    chief.command("clone " + D + "biter")
    chief.command("clone " + D + "dummy")
    alice.command("kill biter")
    alice.command("kill dummy")
    t.quiet(alice, 2.0)
    out = alice.command("vanish") + t.quiet(alice, 1.0)
    check("forget: each enemy that does not notice forgets, and she is told", out, "VANISH 2", "loses sight of you.")
    check("forget: the fight is over for her (nothing hits her, she is not fighting)", t.quiet(alice, 4.0), absent=("hits you", "bites you"))
    check("forget: and she is hidden again", alice.command("score"), "You are sneaking")
    check("forget: the creatures are not fighting her either", chief.command("stat biter"), "enemies 0")
    chief.command("slay biter")
    chief.command("slay dummy")
    t.quiet(alice, 3.5)
    chief.command("gprolls notice:0.0")
    chief.command("clone " + D + "biter")
    alice.command("kill biter")
    t.quiet(alice, 2.0)
    out = alice.command("vanish") + t.quiet(alice, 0.5)
    check("forget: a creature that notices keeps fighting her", out, "VANISH 0", absent=("loses sight",))
    chief.command("gprolls random")
    chief.command("slay biter")


def piece_c(run, chief):
    chief.command("clone " + D + "camper")
    erin = run.bring("erin", "gpmain")
    t.quiet(erin, 0.5)
    check("rest: nothing is restful at first", chief.command("gpcamp 1.0 60"), "CAMP False")
    erin.command("exert")
    start = k.endurance(erin)
    erin.command("rest")
    t.quiet(erin, 8.0)
    plain = k.endurance(erin) - start
    erin.command("stand")
    check("rest: a seated character regains Endurance", f"{plain > 10}", "True")
    check("rest: a weaker or no factor is refused, a room with none says nothing of it", chief.command("gpcamp 5.5 60"), "CAMP False")
    check("rest: a trusted object sets 2.0 for a minute", chief.command("gpcamp 2.0 60"), "CAMP True")
    check("rest: a weaker one than the one running is refused", chief.command("gpcamp 1.5 600"), "CAMP False")
    check("rest: an equal one only extends it", chief.command("gpcamp 2.0 90"), "CAMP True")
    check("rest: a stronger one replaces it", chief.command("gpcamp 2.5 90"), "CAMP True")
    check("rest: and a factor of 2.5 is back to 2.0 for the next, as it is refused", chief.command("gpcamp 2.0 90"), "CAMP False")
    chief.command("gpcamp 2.0 90")  # refused above (weaker); the 2.5 stands
    erin.command("exert")
    t.quiet(erin, 8.0)
    start = k.endurance(erin)
    out = erin.command("rest")
    check("rest: the line says the place is restful", out, "You sit down to rest. The place is restful.")
    check("rest: and score shows the speed (5 x 2.5 = 12.5) with the time left", erin.command("score"), "return 12.5 times as fast", "2.5 times better than usual")
    samples = []
    for _ in range(4):
        t.quiet(erin, 2.0)
        samples.append(k.endurance(erin))
    boosted = (samples[1] - samples[0]) * 4  # the rate over 8 seconds, before the maximum stops it
    check("rest: and she regains much more in the same time", f"{boosted > plain * 1.6}", "True")
    erin.command("stand")


def main():
    run = k.Run("gaps")
    for name, src in (("gpmain", MAIN), ("gpforgiver", FORGIVER), ("gpsurging", SURGING), ("gpplain", PLAINC), ("gpknack", KNACKC)):
        run.write("/classes/" + name, src)
    for name, src in (("gp_shove", SHOVE), ("gp_steady", STEADY), ("gp_aim", AIM), ("gp_interrupt", INTERRUPT), ("gp_forgive", FORGIVE), ("gp_strike", STRIKE), ("gp_plain", PLAIN), ("gp_surge", SURGE), ("gp_vanish", VANISH), ("gp_surger", SURGER), ("sneak", SNEAK3), ("gp_exert", EXERT), ("gp_mend", g.MEND), ("gp_ward", g.WARD), ("gp_costly", g.COSTLY), ("gp_knack", g.KNACK)):
        run.write("/skills/" + name, src)
    for name, src in (("dummy", DUMMY), ("biter", BITER), ("windy", WINDY), ("feldummy", FELDUMMY), ("felbeast", FELBEAST), ("probe", PROBE), ("camper", CAMPER), ("maul", g.MAUL), ("gem", g.GEM), ("shop", g.SHOP), ("cleaver", g.CLEAVER), ("hare", g.HARE)):
        run.write(D + name, src)
    os.makedirs(os.path.join(run.mudlib, "crafting"), exist_ok=True)
    run.write("/crafting/gp_beasts", g.BEASTS)
    run.write("/domains/sktest/hall", g.GPHALL)
    try:
        chief = run.start()
        piece_a(run, chief)
        piece_b(run, chief)
        piece_c(run, chief)
        g.piece_d(run, chief)
    except BaseException:
        run.abort()
        raise
    run.finish("gaps")


if __name__ == "__main__":
    main()
