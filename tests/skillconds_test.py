#!/usr/bin/env python3
"""The conditions and hooks a skill's data can ask for (docs/BUILDING.md, "Conditions a skill can ask for", "Trait hooks"; lint check 26).

Starts the driver on a temporary copy of the mudlib with fixtures of its own (callings with a skill for each condition and traits for each hook, a
sneak skill, slow, quiet and strong creatures, a cloth strip and a buckler).
Checks: a skill usable only within seconds of an enemy's blow missing its user (refused before any blow missed, allowed at once after one, refused again when
the time has passed); a skill that needs and uses up an item (refused without it, one of a stack gone each time, as a clock skill and as a reaction, refused when
it is gone, nothing paid for a refusal); a skill usable only as the blow that opens a fight from hiding (refused unhidden, and while fighting, nothing begun; from
hiding its damage is held to the opener's cap, which is data on the skill); a skill whose factor changes below a share of the target's Vitality (ordinary above it,
the other factor below it); a trait that turns a failed melee hit roll into a glancing blow at a percentage, no critical, no rider, never for a dodge; a trait that
raises block chance and staggers an attacker whose blow was blocked; a trait that adds a damage percentage against creatures with a tag.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5800 python3 tests/skillconds_test.py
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

EXPLOIT = k.skill("ScExploitSkill", "Exploit", "exploit", '''        Summary = "Press an advantage."; Reaction = true; Target = "none"; Effect("wait", 3); AfterMissSeconds = 4;''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "You press the advantage.\\n");
''')
DRESS = k.skill("ScDressSkill", "Dress", "dress", '''        Summary = "Dress a wound."; Target = "none"; EnduranceCost = 5; Preparation = 0; Recovery = 0; ConsumesItem = "strip"; NeedsItemText = "a cloth strip";''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "You dress a wound.\\n");
''')
BIND = k.skill("ScBindSkill", "Bind", "bind", '''        Summary = "Bind a wound."; Reaction = true; Target = "none"; EnduranceCost = 5; Effect("wait", 3); ConsumesItem = "strip"; NeedsItemText = "a cloth strip";''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "You bind a wound.\\n");
''')
STAB = k.skill("ScStabSkill", "Stab", "stab", '''        Summary = "A stab from hiding."; IsAttack = true; Target = "enemy"; EnduranceCost = 5; Recovery = 0.5; ToHitBonus = 40; FromHidingOnly = true;
        Effect("ambush", 60); OpenerCapBase = 60; OpenerCapPerLevel = 15; OpenerCapFloor = 30;
        BlowWords.Add("stab at {target}|stabs at you|stabs at {target}");''')
BLAST = k.skill("ScBlastSkill", "Blast", "blast", '''        Summary = "Hurt a friend (a test of the finishing blow)."; Reaction = true; Target = "friend"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) { target!.Call("TakeDamage", 70, user); TellObject(user, "You blast it.\\n"); }
''')
NICK = k.skill("ScNickSkill", "Nick", "nick", '''        Summary = "Hurt a friend a little."; Reaction = true; Target = "friend"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) { target!.Call("TakeDamage", 15, user); TellObject(user, "You nick it.\\n"); }
''')
FINISH = k.skill("ScFinishSkill", "Finish", "finish", '''        Summary = "A finishing blow."; IsAttack = true; Reaction = true; Target = "enemy"; ToHitBonus = 40; Effect("wait", 3);
        Effect("low_share", 25); Effect("low_factor", 20.0);
        BlowWords.Add("finish {target}|finishes you|finishes {target}");''')
JAB = k.skill("ScJabSkill", "Jab", "jab", '''        Summary = "A jab."; IsAttack = true; Reaction = true; Target = "enemy"; Effect("wait", 3);
        BlowWords.Add("jab at {target}|jabs at you|jabs at {target}");''', '''    public override void OnHit(ObjectRef user, ObjectRef target, int damage) => TellObject(user, "RIDER\\n");
''')
SNEAK = k.skill("SneakSkill", "Sneak", "sneak", '''        Summary = "Move quietly."; Target = "none";''', '''    public int QueryRoomCostAt(int rank) => 1;
    public int QueryNoticeAt(int rank) => 0;
''')
HEAVY = k.trait("ScHeavyTrait", "Heavy Hands", '        Mods["unarmed_min"] = 98; Mods["unarmed_max"] = 95;')
GLANCE = k.trait("ScGlanceTrait", "Glancing", '        Mods["glancing"] = 25;')
HUNTER = k.trait("ScHunterTrait", "Hunter", '        Mods["damage_vs_beast"] = 100;')
BULWARK = k.trait("ScBulwarkTrait", "Bulwark", '        Mods["block"] = 75; Mods["block_stagger"] = 2;')

MAIN = k.calling("ScMainClass", "scmain", skills=("sc_exploit", "sc_dress", "sc_bind", "sc_stab", "sc_blast", "sc_nick", "sc_finish", "sneak"))
GLANCER = k.calling("ScGlancerClass", "scglancer", skills=("sc_jab",), traits=("sc_heavy", "sc_glance"))
HUNTSMAN = k.calling("ScHuntsmanClass", "schuntsman", skills=("sc_jab",), traits=("sc_heavy", "sc_hunter"))
BULL = k.calling("ScBullClass", "scbull", traits=("sc_bulwark",), extra='Kit.Add("/domains/sktest/buckler");')

STRIP = """// @inherit /std/item
public class ScStrip : Item
{
    public override void Create() { Name = "Strip"; Ids.Add("strip"); ShortDesc = "a cloth strip"; LongDesc = "A strip of cloth."; Stackable = true; Value = 1; }
}
"""
BUCKLER = """// @inherit /std/armor
public class ScBuckler : Armor
{
    public override void Create() { Name = "Buckler"; Ids.Add("buckler"); Ids.Add("shield"); ShortDesc = "a buckler"; LongDesc = "A small shield."; Slot = "shield"; ArmorValue = 0; Value = 1; }
}
"""
SLOW = k.monster("ScSlow", "slowpoke", extra="ToHit = -60;", actions='        AddCombatAction("poke", "Poke", preparation: 0, recovery: 3.0, windUp: "");')
DUMMY = k.monster("ScDummy", "dummy", vitality=100, extra="NoRecovery = true;")
FRAIL = k.monster("ScFrail", "frail", vitality=100, extra="Armor = -100; NoRecovery = true;")
ARMORED = k.monster("ScArmored", "armored", vitality=5000, extra="Armor = 100; NoRecovery = true;")
SLIPPERY = k.monster("ScSlippery", "slippery", vitality=5000, extra="Armor = -100; Dodge = 75; NoRecovery = true;")
BEAST = k.monster("ScBeast", "beast", vitality=5000, extra='Armor = -100; NoRecovery = true; Tags.Add("beast");')
PLAIN = k.monster("ScPlain", "plain", vitality=5000, extra="Armor = -100; NoRecovery = true;")
BITER = k.monster("ScBiter", "biter", extra="ToHit = 60; DamageMin = 1; DamageMax = 1; BaseReaction = 1.0;",
                  actions='        AddCombatAction("bite", "Bite", preparation: 0, recovery: 0, windUp: "");')


def lint_of(mudlib):
    out = io.StringIO()
    with redirect_stdout(out):
        status = lint_area.run(mudlib, "/skills/")
    return status, out.getvalue()


def notes(text):
    return [int(n) for n in re.findall(r"[(][+](\d+) damage[)]", text)]


def main():
    run = k.Run("skillconds")
    for name, src in (("/classes/scmain", MAIN), ("/classes/scglancer", GLANCER), ("/classes/schuntsman", HUNTSMAN), ("/classes/scbull", BULL),
                      ("/skills/sc_exploit", EXPLOIT), ("/skills/sc_dress", DRESS), ("/skills/sc_bind", BIND), ("/skills/sc_stab", STAB), ("/skills/sc_blast", BLAST),
                      ("/skills/sc_nick", NICK), ("/skills/sc_finish", FINISH), ("/skills/sc_jab", JAB), ("/skills/sneak", SNEAK), ("/skills/sc_heavy", HEAVY),
                      ("/skills/sc_glance", GLANCE), ("/skills/sc_hunter", HUNTER), ("/skills/sc_bulwark", BULWARK)):
        run.write(name, src)
    for name, src in (("strip", STRIP), ("buckler", BUCKLER), ("slowpoke", SLOW), ("dummy", DUMMY), ("frail", FRAIL), ("armored", ARMORED), ("slippery", SLIPPERY),
                      ("beast", BEAST), ("plain", PLAIN), ("biter", BITER)):
        run.write(D + name, src)

    # ================================================================ the lint (no driver)
    status, out = lint_of(run.mudlib)
    check("lint: the fixtures pass", f"{status}", "0")
    bad = os.path.join(run.work, "bad")
    shutil.copytree(run.mudlib, bad)
    h.write(bad, "/skills/sc_bad1", k.skill("ScBad1Skill", "Bad", "bad1", '        AfterMissSeconds = 99; OpenerCapBase = 300; Effect("low_share", 25);'))
    h.write(bad, "/skills/sc_bad2", k.trait("ScBad2Trait", "Bad", '        Mods["glancing"] = 150; Mods["block_stagger"] = 0; Mods["damage_vs_unicorn"] = 10;'))
    h.write(bad, "/skills/sc_bad3", k.skill("ScBad3Skill", "Bad", "bad3", '        ConsumesItem = "strip";'))
    status, out = lint_of(bad)
    check("lint: a wait of 99 and a cap base of 300 are errors", out, "ERROR /skills/sc_bad1", "AfterMissSeconds 99", "OpenerCapBase 300")
    check("lint: a low share with no low factor is an error", out, 'Effect("low_share") with no Effect("low_factor"')
    check("lint: a glancing percent, a stagger and an unregistered tag are errors", out, 'Mods["glancing"] = 150', 'Mods["block_stagger"] = 0',
          'tag "unicorn" is not registered')
    check("lint: an item with no text is a warning", out, "WARN /skills/sc_bad3", "ConsumesItem has no NeedsItemText")
    check("lint: and the exit status is 1, the good fixtures unnamed", f"{status}", "1")
    check("lint: the good skills are not named", out, absent=("sc_exploit", "sc_stab", "sc_glance", "sc_hunter"))

    try:
        chief = run.start()
        alice = run.bring("alice", "scmain")
        check("setup: Alice has the skills", alice.command("skills"), "exploit", "dress", "stab", "finish")
        alice.command("verbose on")

        # ================================================================ (a) only just after an enemy's blow missed
        chief.command("clone " + D + "slowpoke")
        out = alice.command("exploit")
        check("miss: refused before any blow has missed her", out, "can only be used within 4 seconds of an enemy's blow missing you", absent=("press the advantage",))
        alice.command("kill slowpoke")
        for attempt in range(3):
            seen = t.fight_until(alice, "misses you", timeout=14)
            if "misses you" in seen:
                break
        out = alice.command("exploit")
        check("miss: allowed at once after a blow missed her", out, "You press the advantage.")
        t.quiet(alice, 5.5)
        out = alice.command("exploit")
        check("miss: refused again when the time has passed (the creature acts every 10 seconds)", out, "can only be used within 4 seconds", absent=("press the advantage",))
        chief.command("slay slowpoke")
        t.quiet(alice, 1.0)

        # ================================================================ (b) needs and uses up an item
        e0 = k.endurance(alice)
        out = alice.command("dress")
        check("item: refused without it, with its name", out, "Dress needs a cloth strip.", absent=("dress a wound",))
        check("item: and nothing was paid", f"{k.endurance(alice) >= e0}", "True")
        for i in range(2):
            chief.command("clone " + D + "strip")
            chief.command("drop strip")
            alice.command("get strip")
        check("item: Alice has two strips", alice.command("inventory"), "a cloth strip (x2)")
        t.quiet(alice, 7.0)
        out = alice.command("dress")
        check("item: used as a clock skill, it works", out, "You dress a wound.")
        check("item: and one of the stack is gone", alice.command("inventory"), "a cloth strip", absent=("(x2)",))
        t.quiet(alice, 6.5)
        out = alice.command("bind")
        check("item: used as a reaction, it works", out, "You bind a wound.")
        check("item: and the last one is gone", alice.command("inventory"), absent=("cloth strip",))
        t.quiet(alice, 3.5)
        out = alice.command("bind")
        check("item: with none left a reaction is refused", out, "Bind needs a cloth strip.", absent=("bind a wound",))

        # ================================================================ (c) only as the blow that opens a fight from hiding; the opener's cap is data
        chief.command("clone " + D + "dummy")
        t.drain(alice, 0.5)
        out = alice.command("stab dummy")
        check("hiding: refused in plain sight", out, "Stab can only be used from hiding, as the blow that starts a fight.", absent=("You attack",))
        check("hiding: and no fight began", t.quiet(alice, 1.0), absent=("misses you", "hits you", "scratches you"))
        out = alice.command("sneak")
        check("hiding: she begins to sneak", out, "You begin to move quietly.")
        landed = ""
        for attempt in range(3):
            landed = alice.command("stab dummy") + t.quiet(alice, 1.0)
            if "stab at a dummy" in landed:
                break
            chief.command("slay dummy")
            chief.command("clone " + D + "dummy")
            t.quiet(alice, 8.0)
            alice.command("sneak")
        check("hiding: from hiding it is the blow that opens the fight", landed, "You attack a dummy.", "You stab at a dummy.")
        check("hiding: the opener's cap held it to 60% of the target's 100 (a level-for-level target)", landed, "(+60 damage)", "twists away")
        t.quiet(alice, 7.0)
        out = alice.command("stab dummy")
        check("hiding: once the fight is on it is refused", out, "can only be used from hiding", absent=("You stab",))
        chief.command("slay dummy")
        t.quiet(alice, 1.0)

        # ================================================================ (d) another factor below a share of the target's Vitality
        chief.command("clone " + D + "frail")
        t.quiet(alice, 3.5)
        alice.command("blast frail")           # 100 -> 30
        t.quiet(alice, 3.5)
        out = alice.command("finish frail") + t.quiet(alice, 1.0)
        n = notes(out)
        check("share: at 30% an ordinary blow (a finishing blow is the same as any: at most 8)", f"{bool(n) and max(n) <= 8}", "True")
        t.quiet(alice, 3.5)
        alice.command("nick frail")            # at most 20 -> at most 15
        t.quiet(alice, 3.5)
        out = alice.command("finish frail") + t.quiet(alice, 1.0)
        check("share: below 25% the other factor kills it at once", out, "dies")
        t.quiet(alice, 1.0)

        # ================================================================ (e) a failed melee hit roll becomes a glancing blow (never a dodge)
        gale = run.bring("gale", "scglancer")
        gale.command("verbose on")
        chief.command("clone " + D + "armored")
        out = gale.command("kill armored")
        for i in range(4):
            out += t.quiet(gale, 3.4)
            out += gale.command("jab armored")
        out += t.quiet(gale, 1.0)
        glances = re.findall(r"glancing blow on a armored[.] [(][+](\d+) damage[)]", out)
        check("glance: most of the failed rolls were glancing blows", f"{len(glances) >= 3}", "True")
        check("glance: none was read as a miss", out, absent=("You miss",))
        check("glance: a glancing blow does a quarter of the damage (about 25 of about 102)", f"{bool(glances) and all(20 <= int(g) <= 30 for g in glances)}", "True")
        check("glance: and is never a critical hit", f"{not re.search(r'glancing blow[^\\n]*critical', out)}", "True")
        riders = len(re.findall(r"RIDER", out))
        full = len(re.findall(r"You jab at a armored", out))
        check("glance: and sets off no rider (only the blows that really landed do)", f"{riders}", f"{full}")
        chief.command("slay armored")
        t.quiet(gale, 1.0)
        chief.command("clone " + D + "slippery")
        out = gale.command("kill slippery")
        for i in range(5):
            out += t.quiet(gale, 3.4)
            out += gale.command("jab slippery")
        out += t.quiet(gale, 1.0)
        check("glance: a dodge is not a failed roll: the dodges are dodges", out, "dodges your attack")
        check("glance: a dodge never makes a glancing blow (a target that cannot be missed by the roll gets none, bar a natural 1)", f"{len(re.findall(r'glancing blow', out)) <= 2}", "True")
        chief.command("slay slippery")

        # ================================================================ (e) a damage percentage against a tag
        hunt = run.bring("hunt", "schuntsman")
        hunt.command("verbose on")
        got = {}
        for name in ("beast", "plain"):
            chief.command("clone " + D + name)
            t.quiet(hunt, 3.5)
            seen = []
            for i in range(3):
                out = hunt.command(f"jab {name}") + t.quiet(hunt, 3.5)
                seen = notes(out)
                if seen:
                    break
            got[name] = seen[0] if seen else -1
            chief.command("slay " + name)
            t.quiet(hunt, 1.0)
        check("tag: against a creature tagged beast the blow does double (about 204)", f"{190 <= got['beast'] <= 320}", "True")
        check("tag: against one that is not, the ordinary blow (about 102)", f"{95 <= got['plain'] <= 160}", "True")

        # ================================================================ (e) block chance and a stagger on the attacker
        bull = run.bring("bull", "scbull")
        sc = bull.command("score")
        check("block: with a trait that raises it, her block chance is 90%", sc, "Block 90%")
        chief.command("clone " + D + "biter")
        out = bull.command("kill biter")
        out += t.fight_until(bull, "is staggered", timeout=30)
        check("block: a blow she blocked", out, "You block part of the blow.")
        check("block: throws the attacker off balance, she is told", out, "Your block throws a biter off balance.")
        check("block: and the attacker is staggered", out, "A biter is staggered.")
        chief.command("slay biter")
    except BaseException:
        run.abort()
        raise
    run.finish("skill-condition")


if __name__ == "__main__":
    main()
