#!/usr/bin/env python3
"""Forks and levelled traits (PlayerClass.Fork, TraitAt; /std/adventurer; docs/BUILDING.md, "Forks"; lint check 27).

Starts the driver on a temporary copy of the mudlib with fixtures of its own: a calling with two forks (a skill or a skill, a trait or a trait), a skill and a
trait given at levels, a trainer of ranks, a hall that gives experience and gold, a coach (trusted game code) that changes a fork, and a wizard's object.
Checks: the "still to come" block of `skills`; neither side had before a choice; the level-up line pointing to `choices` (once); score and skills showing a
fork as waiting; the picker list with its confirmation and the world's cost text; changing one's mind before confirming; the choice kept through a logout, and a
fork still open reopened by `choices` after login; the chosen skill working, the other not; a trait fork's effect on a number; a second fork waiting beside the
first ("One more choice is waiting"); a trait given at a level; the ranks trainer offering the chosen side only; a trainer's change (the old side removed, its
running effect ended, its bought ranks reported, the new side given, refusals of every wrong change); that nothing but the picker may open or take a fork; a
wizard's object that cannot change one; and the lint (unique ids, level in range, both sides exist, a side not also given outright).

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5800 python3 tests/fork_test.py
"""
import io
import os
import re
import shutil
import sys
import time
from contextlib import redirect_stdout

os.environ.setdefault("LESMUDOS_TEST_PORT", "5800")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import lint_area  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402

CALLING = k.calling("FkFighterClass", "fighter", skills=("fk_plain",), traits=("fk_gift",),
                    extra='''Fork("duel", 2, "fk_alpha", "fk_beta"); Fork("knack", 3, "fk_hardy", "fk_nimble"); SkillAt("fk_plain", 4); TraitAt("fk_gift", 5);''')

ALPHA = k.skill("FkAlphaSkill", "Alpha", "alpha", '''        Summary = "Puts up a ward."; Reaction = true; Target = "none"; Effect("wait", 3); MaxRank = 2;''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        user.Call<bool>("AddOneShot", "fk_alpha.ward", "Alpha Ward", 60, "incoming_blow", 1, "block=1");
        TellObject(user, "You put up a ward.\\n");
    }
''')
BETA = k.skill("FkBetaSkill", "Beta", "beta", '''        Summary = "Does a small thing."; Reaction = true; Target = "none"; Effect("wait", 3); MaxRank = 2;''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        TellObject(user, "You do the small thing.\\n");
    }
''')
PLAIN = k.skill("FkPlainSkill", "Plain", "plain", '''        Summary = "Does nothing."; Reaction = true; Target = "none"; Effect("wait", 3);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) { TellObject(user, "You do nothing.\\n"); }
''')
HARDY = k.trait("FkHardyTrait", "Hardy", 'Summary = "Harder to hit."; Mods["dodge"] = 10;')
NIMBLE = k.trait("FkNimbleTrait", "Nimble", 'Summary = "Quicker."; Mods["crit"] = 1;')
GIFT = k.trait("FkGiftTrait", "Gift", 'Summary = "A gift."; Mods["crit"] = 1;')

HALL = """// @inherit /std/room
public class SkHall : Room
{
    public override void Create() { ShortDesc = "The Skill Hall"; LongDesc = "A room made for a skill test."; ResetSeconds = 3000; }
    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        AddAction("reward", a => { who.Call("AddXp", int.Parse(a.Trim())); return true; });
        AddAction("gold", a => { who.Call("AddGold", int.Parse(a.Trim())); return true; });
    }
}
"""
TUTOR = """// @inherit /std/trainer
public class FkTutor : Trainer
{
    public override void Create()
    {
        Name = "Tutor"; Ids.Add("tutor"); ShortDesc = "the tutor"; LongDesc = "A tutor.";
        TeachCalling("fkfighter", 2, 2);
    }
}
"""
# Trusted game code: changes a fork (retrain WHO FORK SIDE), and tries to open and take one without the picker (forge WHO).
COACH = """// @inherit /std/thing
public class FkCoach : Thing
{
    public override void Create() { Name = "Coach"; Ids.Add("coach"); }
    public override void Init() { AddAction("retrain", Retrain); AddAction("forge", Forge); }
    private ObjectRef? Who(string name) => Users().FirstOrDefault(u => (u.Call<string>("QueryName") ?? "").ToLowerInvariant() == name.ToLowerInvariant());
    private bool Retrain(string args)
    {
        var w = args.Split(' ');
        var p = Who(w[0]);
        if (p == null) { Write("RETRAIN no player\\n"); return true; }
        Write("RETRAIN " + p.Call<int>("ChangeFork", w[1], w[2]) + "\\n");
        return true;
    }
    private bool Forge(string args)
    {
        var p = Who(args.Trim());
        if (p == null) { Write("FORGE no player\\n"); return true; }
        Write("FORGE open=" + p.Call<bool>("OpenFork", p, "fork:duel") + " take=" + p.Call<bool>("TakeFork", p, "duel|fk_alpha") + "\\n");
        return true;
    }
}
"""
PRANK = """// @inherit /std/thing
public class WrenPrank : Thing
{
    public override void Create() { Name = "Prank"; Ids.Add("prank"); }
    public override void Init() { AddAction("prank", Try); }
    private bool Try(string args)
    {
        var p = Present("wren", Environment(Self));
        if (p == null) { Write("PRANK no player\\n"); return true; }
        Write("PRANK change " + p.Call<int>("ChangeFork", "duel", "fk_beta") + "\\n");
        return true;
    }
}
"""


def lint_of(mudlib):
    out = io.StringIO()
    with redirect_stdout(out):
        status = lint_area.run(mudlib, "/classes/")
    return status, out.getvalue()


def effects_of(c):
    m = re.search(r"Effects: ([^\n]*)", c.command("score"))
    return m.group(1) if m else ""


def dodge(c):
    return t.number(r"Dodge (\d+)%", c.command("score"))


def relogin(run, old, name):
    old.command("quit", marker="Goodbye", timeout=5)
    time.sleep(1.0)
    c = run.bring(name, "fkfighter")
    t.quiet(c, 0.5)
    return c


def engine_levels(mudlib):
    """The experience the players are given here is counted on the engine's own table: a game's world may have one of its own, so it is emptied."""
    path = os.path.join(mudlib, h.WORLD_CONFIG.lstrip("/") + ".cs")
    with open(path, encoding="utf-8") as f:
        source = f.read()
    source = re.sub(r"\b(XpTable|PreviousXpTable)\s*=\s*new int\[\]\s*\{[^}]*\}", r"\1 = new int[0]", source)
    with open(path, "w", encoding="utf-8") as f:
        f.write(source)


def main():
    run = k.Run("fork")
    h.set_world(run.mudlib, ForkCostText="Taking {name} is for good, unless a trainer changes it.")
    engine_levels(run.mudlib)
    run.write("/classes/fkfighter", CALLING)
    for name, src in (("fk_alpha", ALPHA), ("fk_beta", BETA), ("fk_plain", PLAIN), ("fk_hardy", HARDY), ("fk_nimble", NIMBLE), ("fk_gift", GIFT)):
        run.write("/skills/" + name, src)
    run.write("/domains/sktest/hall", HALL)
    run.write(D + "tutor", TUTOR)
    run.write(D + "coach", COACH)
    run.write("/wiz/wren/prank", PRANK)

    # ================================================================ the lint (no driver)
    status, out = lint_of(run.mudlib)
    check("lint: the fixtures pass", f"{status}", "0")
    bad = os.path.join(run.work, "bad")
    shutil.copytree(run.mudlib, bad)
    h.write(bad, "/classes/fkbad1", k.calling("FkBad1Class", "bad1", extra='Fork("duel", 0, "fk_alpha", "fk_beta"); Fork("x1", 101, "fk_alpha", "fk_beta");'))
    h.write(bad, "/classes/fkbad2", k.calling("FkBad2Class", "bad2", skills=("fk_plain",), extra='Fork("x2", 5, "fk_plain", "fk_missing"); Fork("x3", 5, "fk_hardy", "fk_hardy");'))
    status, out = lint_of(bad)
    check("lint: a fork id used twice is an error", out, 'Fork "duel" is also declared in /classes/fk')
    check("lint: a level of 0 or 101 is an error", out, 'Fork "duel": the level must be a whole number from 1 to 100', 'Fork "x1": the level must be a whole number from 1 to 100')
    check("lint: a missing side is an error", out, 'Fork "x2": there is no /skills/fk_missing')
    check("lint: a side given outright is an error", out, 'Fork "x2": fk_plain is also given outright')
    check("lint: two sides that are the same are an error", out, 'Fork "x3": the two sides are the same')
    check("lint: and the exit status is 1", f"{status}", "1")

    try:
        chief = run.start()
        alice = run.bring("alice", "fkfighter")
        alice.command("verbose on")
        t.quiet(alice, 0.5)
        chief.command("clone " + D + "coach")

        # ================================================================ before any choice
        out = alice.command("skills")
        check("before: nothing of either side, and the next level's gain is shown", out, "Still to come (level 2):", "a choice between Alpha and Beta", absent=("A choice is waiting",))
        check("before: score does not say a choice waits", alice.command("score"), absent=("A choice is waiting",))
        check("before: choices says there is none", alice.command("choices"), "You have no choices waiting.")

        # ================================================================ level 2: the first fork
        out = alice.command("reward 100")
        check("level 2: the level-up says there is a choice, in one line", out, "You have reached level 2!", "You have a choice to make: type choices.")
        check("level 2: said once", f"{out.count('You have a choice to make')}", "1")
        out = alice.command("skills")
        check("level 2: skills shows the fork as waiting", out, "A choice is waiting at level 2: Alpha or Beta. Type choices.", absent=("Still to come (level 2)",))
        check("level 2: and the next gain is level 3's", out, "Still to come (level 3):", "a choice between Hardy and Nimble")
        check("level 2: score shows it too", alice.command("score"), "A choice is waiting for you: choices.")
        check("level 2: neither side is had", alice.command("alpha"), "What?")
        check("level 2: neither side, the other", alice.command("beta"), "What?")
        out = alice.command("choices")
        check("level 2: choices opens the list, both options with their kind and line", out, "Your choice at level 2. Choose one:", "1. Alpha", "(skill: alpha) Puts up a ward.", "2. Beta",
              "(skill: beta) Does a small thing.")
        check("level 2: help N", alice.command("help 2"), "Beta")
        out = alice.command("2")
        check("level 2: a number asks to confirm, with the world's cost text", out, "You have chosen Beta. Taking Beta is for good, unless a trainer changes it. Type 2 again to confirm")
        check("level 2: another number changes the mind", alice.command("1"), "You have chosen Alpha. Taking Alpha is for good, unless a trainer changes it.")
        check("level 2: nothing was taken yet", alice.command("alpha"), "What?")
        check("level 2: cancel closes the list", alice.command("cancel"), "You close the list.")
        check("level 2: the fork is still waiting after the list closed", alice.command("score"), "A choice is waiting for you")

        # ================================================================ a logout in between: the fork is registered again at login
        alice = relogin(run, alice, "alice")
        check("login: the fork still waits", alice.command("score"), "A choice is waiting for you: choices.")
        check("login: choices reopens it", alice.command("choices"), "Your choice at level 2. Choose one:", "1. Alpha", "2. Beta")
        alice.command("1")
        out = alice.command("1")
        check("take: the confirmed option is taken, the skill given", out, "You have chosen Alpha: alpha.")
        check("take: the list is closed and nothing is waiting", alice.command("choices"), "You have no choices waiting.")
        check("take: the skill works", alice.command("alpha"), "You put up a ward.")
        check("take: its effect is on her", effects_of(alice), "Alpha Ward")
        out = alice.command("skills")
        check("take: skills lists the chosen side only", out, "Alpha", absent=("Beta", "A choice is waiting"))
        check("take: the other side is not had", alice.command("beta"), "What?")
        check("take: score no longer says a choice waits", alice.command("score"), absent=("A choice is waiting",))

        # ================================================================ kept through a logout
        alice = relogin(run, alice, "alice")
        out = alice.command("skills")
        check("kept: after a login the same side is had", out, "Alpha", absent=("Beta", "A choice is waiting"))
        check("kept: and works", alice.command("alpha"), "You put up a ward.")

        # ================================================================ level 3: a trait fork, with its effect on a number
        base = dodge(alice)
        t.quiet(alice, 0.5)
        out = alice.command("reward 200")
        check("level 3: again the line, and only the new fork", out, "You have reached level 3!", "You have a choice to make: type choices.")
        out = alice.command("skills")
        check("level 3: waiting is the trait fork", out, "A choice is waiting at level 3: Hardy or Nimble.", "Still to come (level 4):", "Plain", absent=("Alpha or Beta",))
        check("level 3: no trait is had yet", f"{dodge(alice)}", f"{base}")
        out = alice.command("choices")
        check("level 3: the list shows the traits", out, "Your choice at level 3. Choose one:", "1. Hardy", "(trait) Harder to hit.", "2. Nimble")
        alice.command("1")
        out = alice.command("1")
        check("level 3: a trait is taken with its own line", out, "You have chosen Hardy.")
        check("level 3: it is listed as a trait", alice.command("skills"), "Traits:", "Hardy")
        check("level 3: and changes the number (dodge 10 points more)", f"{dodge(alice)}", f"{base + 10}")

        # ================================================================ skills and traits given at levels
        out = alice.command("reward 300")
        check("level 4: a skill given at a level is learned then, and no choice is said", out, "You have reached level 4!", "You have learned Plain: plain.", absent=("You have a choice",))
        t.quiet(alice, 3.5)
        check("level 4: and works", alice.command("plain"), "You do nothing.")
        check("level 4: the next gain is a trait", alice.command("skills"), "Still to come (level 5):", "Gift (trait)")
        out = alice.command("reward 400")
        check("level 5: a trait given at a level is gained then", out, "You have reached level 5!", "You have gained Gift.")
        check("level 5: and listed", alice.command("skills"), "Gift", absent=("Still to come",))

        # ================================================================ the trainer teaches ranks of the chosen side only
        chief.command("clone " + D + "tutor")
        alice.command("gold 200")
        out = alice.command("ranks")
        check("ranks: the chosen side is offered", out, "Alpha II (alpha)", absent=("Beta", "Nimble"))
        alice.command("cancel")
        out = alice.command("train alpha")
        check("ranks: and bought", out, "You have learned Alpha II.")
        check("ranks: now rank II", alice.command("skills"), "Alpha II")
        check("ranks: the other side is not one of her skills", alice.command("train beta"), "Beta is not one of your skills.")

        # ================================================================ only the picker opens or takes a fork
        bob = run.bring("bob", "fkfighter")
        bob.command("reward 300")
        t.quiet(bob, 0.5)
        check("forge: trusted code cannot open or take a fork for a player (only the picker may)", chief.command("forge bob"), "FORGE open=False take=False")
        check("forge: and nothing was taken", bob.command("alpha"), "What?")
        out = bob.command("choices")
        check("two waiting: choices opens the first and says one more waits", out, "Your choice at level 2. Choose one:", "One more choice is waiting.")
        bob.command("2")
        check("two waiting: a take", bob.command("2"), "You have chosen Beta: beta.")
        out = bob.command("choices")
        check("two waiting: then the next", out, "Your choice at level 3. Choose one:", absent=("more choice",))
        bob.command("2")
        check("two waiting: the second", bob.command("2"), "You have chosen Nimble.")
        check("two waiting: none left", bob.command("choices"), "You have no choices waiting.")
        check("two waiting: and the choice runs", bob.command("beta"), "You do the small thing.")

        # ================================================================ a trainer changes a fork
        t.quiet(alice, 3.5)
        check("change: her ward is running", effects_of(alice), "Alpha Ward")
        out = chief.command("retrain alice duel fk_beta")
        check("change: the coach is told the ranks bought in the side given up (one, rank II)", out, "RETRAIN 1")
        check("change: she is told", t.quiet(alice, 1.0), "You give up Alpha.", "You take up Beta: beta.")
        check("change: the old side's running effect was ended", effects_of(alice), absent=("Alpha Ward",))
        check("change: the old skill is gone", alice.command("alpha"), "What?")
        check("change: the new one is given", alice.command("beta"), "You do the small thing.")
        out = alice.command("skills")
        check("change: skills lists the new side only", out, "Beta", absent=("Alpha",))
        check("change: the old rank is gone with it (no second refund, nothing owed)", chief.command("retrain alice duel fk_alpha"), "RETRAIN 0")
        check("change: changing back gives the first side at rank I", alice.command("skills"), "Alpha", absent=("Alpha II",))
        check("change: the same side again is refused", chief.command("retrain alice duel fk_alpha"), "RETRAIN -1")
        check("change: a side that is not the fork's is refused", chief.command("retrain alice duel fk_hardy"), "RETRAIN -1")
        check("change: a fork that does not exist is refused", chief.command("retrain alice nothing fk_beta"), "RETRAIN -1")
        dodge_before = dodge(alice)
        check("change: a trait fork is changed too (no ranks)", chief.command("retrain alice knack fk_nimble"), "RETRAIN 0")
        check("change: its effect on the number goes", f"{dodge(alice)}", f"{dodge_before - 10}")
        check("change: and the new trait is listed", alice.command("skills"), "Nimble", absent=("Hardy",))
        carl = run.bring("carl", "fkfighter")
        carl.command("reward 100")
        check("change: a fork not yet chosen cannot be changed", chief.command("retrain carl duel fk_alpha"), "RETRAIN -1")
        check("change: and nothing was given", carl.command("alpha"), "What?")

        # ================================================================ a wizard's object
        wren = run.bring("wren", "fkfighter")
        check("sandbox: wren becomes a level 1 wizard", chief.command("promote wren 1"), "is now wizard level 1")
        wren.command("goto " + D + "hall")
        wren.command("reward 100")
        wren.command("choices")
        wren.command("1")
        wren.command("1")
        check("sandbox: wren has chosen", wren.command("alpha"), "You put up a ward.")
        check("sandbox: she steps into her workshop", wren.command("goto /wiz/wren/lab"), "Wren's Lab")
        check("sandbox: and clones her object there", wren.command("clone /wiz/wren/prank"), "Cloned /wiz/wren/prank")
        out = wren.command("prank")
        check("sandbox: her object cannot change a fork", out, absent=("PRANK change 0", "PRANK change 1"))
        wren.command("goto " + D + "hall")
        check("sandbox: and her choice stands", wren.command("skills"), "Alpha", absent=("Beta",))
    except BaseException:
        run.abort()
        raise
    run.finish("fork")


if __name__ == "__main__":
    main()
