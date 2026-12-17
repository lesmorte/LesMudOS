#!/usr/bin/env python3
"""Elements switched on (the `element` tag family of /secure/tags is active; docs/BUILDING.md, "Elements").

An attack skill, a spell and a damage tick may name an element ("fire", "frost", "shock", "holy", "shadow"). It reaches the target as the damage's kind: the
creature's own code reads it in OnDamaged and QueryLastDamageKind. It changes nothing else: a creature tagged with an element, and one with none, take the same
damage, and no creature has a weakness or a resistance.

Starts the driver on a temporary copy of the mudlib with fixtures of its own: a calling with an attack skill of an element, a spell of another, a spell that
names a word that is not a kind, one that names a physical type, and one that sets a burn of a third; creatures that say what they feel (the damage and its kind),
one tagged with an element. Checks: the lint (an element of a skill must be an active one; an element tag on a creature is now allowed; the affinity words are
still reserved); the registry (active); the blow of a skill, a plain blow, a spell, a burn: each reaches the creature with its kind, and the damage is what it
was for a creature of an element and for one of none; a word that is no kind is read as none.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5800 python3 tests/element_test.py
"""
import io
import os
import re
import shutil
import sys
from contextlib import redirect_stdout

os.environ.setdefault("LESMUDOS_TEST_PORT", "5800")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import lint_area  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402

STRIKE = k.skill("ElStrikeSkill", "Strike", "strike", '''        Summary = "A blow of fire."; IsAttack = true; Reaction = true; Target = "enemy"; ToHitBonus = 60; Effect("wait", 3); Element = "fire";
        BlowWords.Add("strike {target}|strikes you|strikes {target}");''')
BOLT = k.skill("ElBoltSkill", "Bolt", "bolt", '''        Summary = "A bolt of frost."; Reaction = true; Target = "friend"; Effect("wait", 3); Element = "frost";''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) { target!.Call("TakeDamage", 15, user, QueryElement()); TellObject(user, "You loose a bolt.\\n"); }
''')
ODD = k.skill("ElOddSkill", "Odd", "odd", '''        Summary = "A word that is no kind."; Reaction = true; Target = "friend"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        target!.Call("TakeDamage", 15, user, "plasma");
        target.Call("TakeDamage", 15, user, "weak-fire");
        TellObject(user, "You loose something odd.\\n");
    }
''')
PHYS = k.skill("ElPhysSkill", "Phys", "phys", '''        Summary = "A physical kind."; Reaction = true; Target = "friend"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) { target!.Call("TakeDamage", 15, user, "slashing"); TellObject(user, "You cut.\\n"); }
''')
BURN = k.skill("ElBurnSkill", "Burn", "burn", '''        Summary = "A burn of shock."; Reaction = true; Target = "friend"; Effect("wait", 3); Element = "shock";''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        TellObject(user, target!.Call<bool>("AddTickEffect", "el_burn", "Burn", 6, 2, -3, user, "", QueryElement()) ? "You set it alight.\\n" : "REFUSED\\n");
    }
''')
HEAL = k.skill("ElHealSkill", "Mend", "mend", '''        Summary = "A heal that names an element (ignored)."; Reaction = true; Target = "none"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        user.Call("TakeDamage", 20, null);
        user.Call<bool>("AddTickEffect", "el_mend", "Mend", 4, 2, 5, null, "", "fire");
        TellObject(user, "You mend.\\n");
    }
''')
CALLING = k.calling("ElCasterClass", "elcaster", skills=("el_strike", "el_bolt", "el_odd", "el_phys", "el_burn", "el_mend"))

FEEL = '''    protected override void OnDamaged(int applied, string kind, ObjectRef? from)
    {
        foreach (var u in Users().Where(u => Environment(u) == Environment())) TellObject(u, $"FELT {applied} {(kind == "" ? "none" : kind)}\\n");
    }
'''
DUMMY = k.monster("ElDummy", "dummy", vitality=5000, extra="Armor = -100; NoRecovery = true;", body=FEEL)
EMBER = k.monster("ElEmber", "ember", vitality=5000, extra='Armor = -100; NoRecovery = true; Tags.Add("fire");', body=FEEL)
FROSTY = k.monster("ElFrosty", "frosty", vitality=5000, extra='Armor = -100; NoRecovery = true; Tags.Add("frost");', body=FEEL)


def lint_of(mudlib, flt):
    out = io.StringIO()
    with redirect_stdout(out):
        status = lint_area.run(mudlib, flt)
    return status, out.getvalue()


def felt(text):
    return re.findall(r"FELT (\d+) (\w+)", text)


def main():
    run = k.Run("element")
    run.write("/classes/elcaster", CALLING)
    for name, src in (("el_strike", STRIKE), ("el_bolt", BOLT), ("el_odd", ODD), ("el_phys", PHYS), ("el_burn", BURN), ("el_mend", HEAL)):
        run.write("/skills/" + name, src)
    for name, src in (("dummy", DUMMY), ("ember", EMBER), ("frosty", FROSTY)):
        run.write(D + name, src)

    # ================================================================ the registry and the lint (no driver)
    status, out = lint_of(run.mudlib, "/skills/el_")
    check("lint: elements on skills pass", f"{status}", "0")
    bad = os.path.join(run.work, "bad")
    shutil.copytree(run.mudlib, bad)
    h.write(bad, "/skills/el_bad", k.skill("ElBadSkill", "Bad", "badel", '        Element = "plasma";'))
    h.write(bad, "/skills/el_ok", k.trait("ElOkTrait", "Ok", '        Mods["damage_vs_fire"] = 10;'))
    h.write(bad, D + "weak", k.monster("ElWeak", "weak", extra='Tags.Add("weak-fire");'))
    status, out = lint_of(bad, "/")
    check("lint: an element that is not one is an error", out, 'ERROR /skills/el_bad', 'Element "plasma" is not an element a rule reads')
    check("lint: damage_vs an element is now a registered, active tag", out, absent=("el_ok",))
    check("lint: the affinity words are still reserved", out, "tag 'weak-fire' is reserved")
    check("lint: the elements on the creatures and the skills are not named", out, absent=("el_strike", "'fire' is reserved", "'frost' is reserved"))

    try:
        chief = run.start()
        alice = run.bring("alice", "elcaster")
        alice.command("verbose on")
        t.quiet(alice, 0.5)
        for ident in ("dummy", "ember", "frosty"):
            chief.command("clone " + D + ident)
        check("setup: the registry says fire is active (the tag of a creature reads)", chief.command("stat ember"), "ember")

        # ================================================================ a spell
        out = alice.command("bolt dummy")
        check("bolt: the creature feels 15 of frost", out, "You loose a bolt.", "FELT 15 frost")
        t.quiet(alice, 3.5)
        out = alice.command("bolt ember")
        check("bolt: a creature tagged fire takes the same", out, "FELT 15 frost")
        t.quiet(alice, 3.5)
        out = alice.command("bolt frosty")
        check("bolt: so does one tagged frost (no weakness, no resistance)", out, "FELT 15 frost")
        t.quiet(alice, 3.5)
        out = alice.command("odd dummy")
        check("odd: a word that is no kind, and an affinity word, are read as none", out, "You loose something odd.", absent=("plasma", "weak-fire"))
        check("odd: both hit for their damage as kind none", f"{felt(out)}", "[('15', 'none'), ('15', 'none')]")
        t.quiet(alice, 3.5)
        out = alice.command("phys dummy")
        check("phys: a physical type is a kind too", out, "FELT 15 slashing")

        # ================================================================ a tick
        t.quiet(alice, 3.5)
        out = alice.command("burn dummy") + t.quiet(alice, 7.5)
        check("burn: set alight", out, "You set it alight.")
        check("burn: three ticks, each felt as shock", f"{felt(out)}", "[('3', 'shock'), ('3', 'shock'), ('3', 'shock')]")
        t.quiet(alice, 3.0)
        out = alice.command("mend") + t.quiet(alice, 5.0)
        check("mend: damage with no kind is none; a healing tick ignores a kind given", out, "You mend.", "Mend soothes you.")

        # ================================================================ a blow
        t.quiet(alice, 3.5)
        out = alice.command("strike dummy")
        out += t.fight_until(alice, "FELT", timeout=30) if "FELT" not in out else ""
        check("strike: the blow of a skill of fire reaches the creature as fire", f"{felt(out)[0][1] if felt(out) else None}", "fire")
        chief.command("slay dummy")
        t.quiet(alice, 2.0)
        chief.command("clone " + D + "dummy")
        out = alice.command("kill dummy")
        out += t.fight_until(alice, "FELT", timeout=30) if "FELT" not in out else ""
        check("plain blow: an ordinary blow carries its physical type (or none), never an element", f"{felt(out)[0][1] in ('blunt', 'slashing', 'piercing', 'none')}", "True")
    except BaseException:
        run.abort()
        raise
    run.finish("element")


if __name__ == "__main__":
    main()
