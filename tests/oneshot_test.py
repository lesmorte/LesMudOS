#!/usr/bin/env python3
"""One-shots: a timed effect with charges that an event uses up (Living.AddOneShot; docs/BUILDING.md, "One-shots").

Starts the driver on a temporary copy of the mudlib with fixtures of its own (a calling with reactions that place a one-shot of each event and mode, a
creature that bites for 4, one that is hit and does not bite back, a burn on oneself, a blow of 999 at oneself, and a wizard's object).
Checks: incoming_blow in block mode (the first blow that would land does no damage, a line to the bearer, then the effect is spent and the next blow lands)
and in miss mode with two charges; the effect's own time running out with a line; a tick not using up a blow one-shot; outgoing_blow with a bonus (the
first landing blow is far bigger, the next is not) and with a critical hit; a tick the bearer places not using an outgoing one-shot; lethal (left at a
share of the maximum, from a blow of 999 and from a tick, then spent; the next death is a death); the refusals of every wrong option; a wizard's object.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5800 python3 tests/oneshot_test.py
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


def shot_skill(cls, title, command, call, line):
    return k.skill(cls, title, command, f'''        Summary = "{title}."; Reaction = true; Target = "none"; Effect("wait", 3);''', f'''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {{
        var ok = {call};
        TellObject(user, ok ? "{line}\\n" : "REFUSED {title}\\n");
    }}
''')


def add(event, charges, options, ident, name, seconds=30, wording=""):
    tail = f', "{wording}"' if wording else ""
    return f'user.Call<bool>("AddOneShot", "{ident}", "{name}", {seconds}, "{event}", {charges}, "{options}"{tail})'


GUARD = shot_skill("OsGuardSkill", "Guard", "guard", add("incoming_blow", 1, "block=1", "guard", "Guard"), "You raise a guard.")
LUCK = shot_skill("OsLuckSkill", "Luck", "luck", add("incoming_blow", 2, "miss=1", "luck", "Luck"), "You trust to luck.")
FLASH = shot_skill("OsFlashSkill", "Flash", "flash", add("incoming_blow", 1, "block=1", "flash", "Flash", seconds=2), "You flash a guard.")
EDGE = shot_skill("OsEdgeSkill", "Edge", "edge", add("outgoing_blow", 1, "bonus=900", "edge", "Edge"), "You sharpen your next blow.")
FURY = shot_skill("OsFurySkill", "Fury", "fury", add("outgoing_blow", 1, "crit=1", "fury", "Fury", wording="Fury burns in you.|Fury is gone.|Fury cools."), "You gather fury.")
SAVE = shot_skill("OsSaveSkill", "Save", "abide", add("lethal", 1, "share=25", "save", "Save"), "You are warded against death.")
SMASH = k.skill("OsSmashSkill", "Smash", "smash", '''        Summary = "Smash."; Reaction = true; Target = "none"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        TellObject(user, "You are struck down.\\n");
        user.Call("TakeDamage", 999, null);
    }
''')
DEADBURN = shot_skill("OsDeadBurnSkill", "Deadburn", "deadburn", 'user.Call<bool>("AddTickEffect", "deadburn", "Deadburn", 2, 2, -500, null)', "A fire takes hold of you.")
EMBER = k.skill("OsEmberSkill", "Ember", "ember", '''        Summary = "Ember."; Reaction = true; Target = "friend"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        (target ?? user).Call<bool>("AddTickEffect", "ember", "Ember", 6, 2, -1, user);
        TellObject(user, "You set it smouldering.\\n");
    }
''')
BAD = k.skill("OsBadSkill", "Bad", "bad", '''        Summary = "Bad."; Reaction = true; Target = "none"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        var any = false;
        foreach (var (e, c, o) in new[] { ("nothing", 1, "block=1"), ("incoming_blow", 0, "block=1"), ("incoming_blow", 1, "block=1;miss=1"), ("incoming_blow", 1, ""),
                                           ("outgoing_blow", 1, ""), ("outgoing_blow", 1, "bonus=0"), ("lethal", 1, "share=0"), ("lethal", 1, "share=101"), ("lethal", 99, "share=50"),
                                           ("incoming_blow", 1, "block=x") })
            any |= user.Call<bool>("AddOneShot", "bad", "Bad", 10, e, c, o);
        any |= user.Call<bool>("AddOneShot", "bad", "Bad", 0, "incoming_blow", 1, "block=1");
        TellObject(user, any ? "WRONGLY accepted\\n" : "REFUSED Bad\\n");
    }
''')
CALLING = k.calling("OsFighterClass", "fighter", skills=("os_guard", "os_luck", "os_flash", "os_edge", "os_fury", "os_save", "os_smash", "os_deadburn", "os_ember", "os_bad"))

BITER = k.monster("OsBiter", "biter", extra="ToHit = 60; DamageMin = 4; DamageMax = 4; BaseReaction = 1.0;",
                  actions='        AddCombatAction("bite", "Bite", preparation: 0, recovery: 0, windUp: "");')
PUNCHBAG = k.monster("OsBag", "bag", extra="Armor = -100; NoRecovery = true;")
PRANK = r"""// @inherit /std/thing
public class WrenPrank : Thing
{
    public override void Create() { Name = "Prank"; Ids.Add("prank"); }
    public override void Init() { AddAction("prank", Try); }
    private bool Try(string args)
    {
        var p = Present("wren", Environment(Self));
        if (p == null) { Write("PRANK no player\n"); return true; }
        Write("PRANK shot " + p.Call<bool>("AddOneShot", "pest", "Pest", 10, "lethal", 1, "share=50") + "\n");
        return true;
    }
}
"""


def effects_of(c):
    m = re.search(r"Effects: ([^\n]*)", c.command("score"))
    return m.group(1) if m else ""


def main():
    run = k.Run("oneshot")
    run.write("/classes/osfighter", CALLING)
    for name, src in (("os_guard", GUARD), ("os_luck", LUCK), ("os_flash", FLASH), ("os_edge", EDGE), ("os_fury", FURY), ("os_save", SAVE), ("os_smash", SMASH),
                      ("os_deadburn", DEADBURN), ("os_ember", EMBER), ("os_bad", BAD)):
        run.write("/skills/" + name, src)
    run.write(D + "biter", BITER)
    run.write(D + "bag", PUNCHBAG)
    run.write("/wiz/wren/prank", PRANK)
    try:
        chief = run.start()
        alice = run.bring("alice", "osfighter")
        check("setup: Alice is a Fighter", alice.command("skills"), "guard", "edge", "abide")
        alice.command("verbose on")
        t.quiet(alice, 0.5)

        # ================================================================ incoming_blow, block: the next blow that would land does nothing
        chief.command("clone " + D + "biter")
        chief.command("restore alice")
        check("guard: the skill places it", alice.command("guard"), "You raise a guard.")
        check("guard: it is on her", effects_of(alice), "Guard (")
        alice.command("kill biter")
        out = t.fight_until(alice, "Guard is spent.", timeout=25)
        check("guard: the first blow that would land is turned aside, with a line to the bearer", out, "Guard turns a biter's blow aside.")
        check("guard: the effect ends with its line", out, "Guard is spent.")
        check("guard: the blow did no damage (nothing was lost before the effect was spent)", out.split("Guard is spent.")[0], absent=("(-4 damage)",))
        check("guard: and the blow's rider did not run: the attacker is not told it hit", out.split("Guard is spent.")[0], absent=("bites you",))
        out = t.fight_until(alice, "(-4 damage)", timeout=20)
        check("guard: afterwards blows land as before", out, "(-4 damage)")
        check("guard: and the effect is gone from her", effects_of(alice), absent=("Guard",))
        chief.command("slay biter")

        # ================================================================ incoming_blow, miss: two charges
        t.quiet(alice, 3.5)
        chief.command("clone " + D + "biter")
        chief.command("restore alice")
        check("luck: two charges, in miss mode", alice.command("luck"), "You trust to luck.")
        alice.command("kill biter")
        out = t.fight_until(alice, "Luck is spent.", timeout=30)
        check("luck: two blows were turned wide, each with its line", f"{len(re.findall(r'Luck turns a biter.s blow wide: it misses you', out))}", "2")
        check("luck: and then it is spent", out, "Luck is spent.")
        check("luck: the made-to-miss blows read as misses to the one who struck them (no damage before it was spent)", out.split("Luck is spent.")[0], absent=("(-4 damage)",))
        chief.command("slay biter")

        # ================================================================ the time runs out
        t.quiet(alice, 3.0)
        alice.command("flash")
        out = t.quiet(alice, 3.0)
        check("expiry: an effect whose time ran out says so", out, "Flash fades.")
        check("expiry: and it is gone", effects_of(alice), absent=("Flash",))

        # ================================================================ a tick does not use a blow one-shot (and lethal triggers on a tick)
        t.quiet(alice, 1.0)
        chief.command("restore alice")
        alice.command("guard")
        t.quiet(alice, 3.5)
        alice.command("ember")           # a tick of 1 on herself, six times
        out = t.quiet(alice, 6.5)
        check("tick: damage that is not a blow reached her", out, "Ember hurts you.")
        check("tick: and the guard is still waiting for a blow", effects_of(alice), "Guard (")

        # ================================================================ outgoing_blow: bonus
        chief.command("clone " + D + "bag")
        t.quiet(alice, 3.5)
        check("edge: it is placed", alice.command("edge"), "You sharpen your next blow.")
        t.quiet(alice, 3.5)
        alice.command("ember bag")        # a tick she places on another: not her blow
        t.quiet(alice, 2.5)
        check("edge: a tick the bearer places does not use it up", effects_of(alice), "Edge (")
        out = alice.command("kill bag")
        out += t.fight_until(alice, "Edge is spent.", timeout=20)
        notes = [int(n) for n in re.findall(r"[(][+](\d+) damage[)]", out)]
        check("edge: it lends its force, with its line", out, "Edge lends your blow its force.", "Edge is spent.")
        check("edge: the first blow that landed was far bigger than an ordinary one (9 times more on 2 to 5)", f"{bool(notes) and notes[0] >= 18}", "True")
        out = t.quiet(alice, 14.0)
        notes = [int(n) for n in re.findall(r"[(][+](\d+) damage[)]", out)]
        check("edge: and the next blows are ordinary", f"{bool(notes) and max(notes) <= 8}", "True")
        chief.command("slay bag")

        # ================================================================ outgoing_blow: a certain critical hit, with its own lines
        t.quiet(alice, 3.0)
        chief.command("clone " + D + "bag")
        check("fury: it is placed", alice.command("fury"), "You gather fury.")
        out = alice.command("kill bag")
        out += t.fight_until(alice, "Fury is gone.", timeout=20)
        check("fury: its own line when used", out, "Fury burns in you.")
        check("fury: the blow was a critical hit", out, "A critical hit!")
        check("fury: its own line when its last charge is gone", out, "Fury is gone.")
        chief.command("slay bag")

        # ================================================================ lethal
        t.quiet(alice, 3.5)
        chief.command("restore alice")
        alice.command("guard")           # clear the old guard by replacing it; nothing else is needed
        t.quiet(alice, 3.5)
        check("save: it is placed", alice.command("abide"), "You are warded against death.")
        t.quiet(alice, 3.5)
        out = alice.command("smash") + t.quiet(alice, 0.8)
        check("save: a blow of 999 leaves her at a quarter of her maximum (30: 8)", out, "Save holds death back: you are left with 8 Vitality.", "Save is spent.")
        check("save: she is alive and has 8", f"{k.vitality(alice)}", "8")
        t.quiet(alice, 3.0)
        chief.command("restore alice")
        t.quiet(alice, 0.5)
        alice.command("abide")
        t.quiet(alice, 3.5)
        alice.command("deadburn")
        out = t.quiet(alice, 3.0)
        check("save: a tick that would kill is caught the same way", out, "Save holds death back", "left with 8 Vitality")
        t.quiet(alice, 3.0)
        out = alice.command("smash") + t.quiet(alice, 1.5)
        check("save: with it spent, the next death is a death", out, "You have died!")

        # ================================================================ wrong options and a wizard's object
        t.quiet(alice, 3.5)
        out = alice.command("bad")
        check("range: an unknown event, no charges, both modes, no mode, no bonus, no share, a share of 0 or 101, too many charges, a bad number, no time: all refused", out, "REFUSED Bad", absent=("WRONGLY",))
        wren = run.bring("wren", "osfighter")
        check("sandbox: wren becomes a level 1 wizard", chief.command("promote wren 1"), "is now wizard level 1")
        check("sandbox: she steps into her workshop", wren.command("goto /wiz/wren/lab"), "Wren's Lab")
        check("sandbox: and clones her object there", wren.command("clone /wiz/wren/prank"), "Cloned /wiz/wren/prank")
        out = wren.command("prank")
        check("sandbox: her object cannot place a one-shot on a player", out, "PRANK shot False")
        check("sandbox: and nothing is on Wren", effects_of(wren), absent=("Pest",))
    except BaseException:
        run.abort()
        raise
    run.finish("one-shot")


if __name__ == "__main__":
    main()
