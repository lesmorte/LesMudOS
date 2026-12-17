#!/usr/bin/env python3
"""Several targets: MaxTargets on an attack skill, a reaction or a spell (/std/skill; docs/BUILDING.md, "Several targets"; lint check 26).

Starts the driver on a temporary copy of the mudlib with fixtures of its own (a calling with a three-target clock skill, a three-target reaction, a
three-target spell, a single-target skill and a spell that asks for targets without having them; quiet creatures; a protected one and a peaceful one;
a creature that uses a two-target reaction on a player).
Checks: the named target first, then those already fighting the user, then the others in the room, up to the cap; a creature not yet in the fight joins
it; a protected creature, a peaceful one and another player are never struck; each target has its own hit, dodge and block rolls (a creature that
dodges and one that is hard to hit are told apart from a plain one, over several uses of a reaction); the damage factor applies to each target; a
spell gets its targets from the engine and rolls for each; a skill without MaxTargets gets the one it named; a creature's multi-target reaction
reaches the players in the room and not the other creatures; a wizard's object cannot widen a skill's targets; the lint's range for MaxTargets.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5800 python3 tests/targets_test.py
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

# A clock skill on three targets at a tenth of the weapon damage each (so that every landed blow shows as 1 damage); one word for the blow.
CLEAVE = k.skill("TgCleaveSkill", "Sweep", "sweep", '''        Summary = "A sweep."; EnduranceCost = 5; IsAttack = true; Target = "enemy"; Recovery = 0.5; ToHitBonus = 30;
        MaxTargets = 3; DamageFactor = 0.1;
        BlowWords.Add("sweep at {target}|sweeps at you|sweeps at {target}");''')
# The same as a reaction, on three targets, for the rolls test (a 3 s wait, the shortest the shared lock allows).
SNAP = k.skill("TgSnapSkill", "Snap", "snap", '''        Summary = "A snap."; EnduranceCost = 2; IsAttack = true; Reaction = true; Target = "enemy"; ToHitBonus = 30;
        MaxTargets = 3; DamageFactor = 0.1; Effect("wait", 3);
        BlowWords.Add("snap at {target}|snaps at you|snaps at {target}");''')
# A creature's two-target reaction.
PAIR = k.skill("TgPairSkill", "Pair", "pair", '''        Summary = "A pair of blows."; IsAttack = true; Reaction = true; Target = "enemy"; ToHitBonus = 60;
        MaxTargets = 2; Effect("wait", 3);
        BlowWords.Add("strike at {target}|strikes at you|strikes at {target}");''')
# One target: the same without MaxTargets.
SINGLE = k.skill("TgSingleSkill", "Poke", "poke", '''        Summary = "A poke."; EnduranceCost = 2; IsAttack = true; Target = "enemy"; Recovery = 0.5; ToHitBonus = 30; DamageFactor = 0.1;
        BlowWords.Add("poke at {target}|pokes at you|pokes at {target}");''')
# A spell on three targets: each one rolls its own dodge; the engine says who the targets are.
ARC = k.skill("TgArcSkill", "Arc", "arc", '''        Summary = "An arc of light."; Kind = "spell"; FocusCost = 5; Target = "enemy"; Recovery = 0.5; MaxTargets = 3;''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        foreach (var each in user.Call<List<ObjectRef>>("TargetsForSkill", target) ?? new List<ObjectRef>())
        {
            var name = each.Call<string>("QueryLabel") ?? "it";
            if (each.Call<bool>("RollDodge")) { TellObject(user, "ARC dodged " + name + "\\n"); continue; }
            var applied = Math.Max(0, each.Call<int>("ApplyDamage", 1, user));
            TellObject(user, "ARC struck " + name + "\\n");
            each.Call("FinishDamage", user);
        }
    }
''')
# A spell that asks for targets but has no MaxTargets: it gets the named one alone.
PEEK = k.skill("TgPeekSkill", "Peek", "peek", '''        Summary = "A peek."; Kind = "spell"; FocusCost = 1; Target = "enemy"; Recovery = 0.5;''', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        var all = user.Call<List<ObjectRef>>("TargetsForSkill", target) ?? new List<ObjectRef>();
        TellObject(user, "PEEK " + all.Count + "\\n");
    }
''')
CALLING = k.calling("TgFighterClass", "fighter", skills=("tg_cleave", "tg_snap", "tg_single", "tg_arc", "tg_peek"))

WARDED = k.monster("TgWarded", "warded").replace("    public override void Create()", '''    public override string? FightRefusal(ObjectRef attacker) => "The warded one is not to be fought.";
    public override void Create()''', 1)
DOVE = k.monster("TgDove", "dove").replace("    public override void Create()", '''    public override bool QueryPeaceful() => true;
    public override void Create()''', 1)
REACTOR = k.monster("TgReactor", "reactor", extra="ToHit = 60;", body='''
    /// <summary>The creature uses a skill on the first player here named in the argument, through its own UseSkill.</summary>
    public string TestUse(string args)
    {
        var w = args.Split(' ');
        var target = AllInventory(Environment()).FirstOrDefault(o => o.IsAlive && o.Call<bool>("IsPlayerCharacter") && (o.Call<string>("QueryName") ?? "").ToLowerInvariant() == w[1]);
        if (target == null) return "no target";
        return UseSkill(LoadObject("/skills/" + w[0]), target) ?? "ok";
    }
''')
PROBE = r"""// @inherit /std/thing
public class TgProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("tguse", a => { var who = ThisPlayer(); if (who == null || who.Call<int>("QueryWizLevel") < 10) return false;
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
        var other = Present("alpha", Environment(Self));
        if (p == null || other == null) { Write("PRANK missing\n"); return true; }
        var got = p.Call<List<ObjectRef>>("TargetsForSkill", other);
        Write("PRANK count " + (got == null ? "none" : got.Count.ToString()) + "\n");
        return true;
    }
}
"""

NAMES = ("alpha", "beta", "gamma", "delta")


def lint_of(mudlib):
    out = io.StringIO()
    with redirect_stdout(out):
        status = lint_area.run(mudlib, "/skills/")
    return status, out.getvalue()


def lines_for(text, name):
    """The attack lines about one creature: its hits, its misses and its dodges."""
    return [ln for ln in text.splitlines() if re.search(rf"(sweep at|snap at|poke at|You miss).* an? {name}\b|An? {name} dodges your", ln) and name in ln]


def main():
    run = k.Run("targets")
    run.write("/classes/tgfighter", CALLING)
    for name, src in (("tg_cleave", CLEAVE), ("tg_snap", SNAP), ("tg_single", SINGLE), ("tg_arc", ARC), ("tg_peek", PEEK), ("tg_pair", PAIR)):
        run.write("/skills/" + name, src)
    for name in NAMES:
        run.write(D + name, k.monster("Tg" + name.title(), name))
    run.write(D + "warded", WARDED)
    run.write(D + "dove", DOVE)
    run.write(D + "dodger", k.monster("TgDodger", "dodger", extra="Dodge = 75;"))
    run.write(D + "armored", k.monster("TgArmored", "armored", extra="Armor = 100;"))
    run.write(D + "plain", k.monster("TgPlain", "plain"))
    run.write(D + "reactor", REACTOR)
    run.write(D + "probe", PROBE)
    run.write("/wiz/wren/prank", PRANK)

    # ================================================================ the lint (no driver)
    status, out = lint_of(run.mudlib)
    check("lint: skills with MaxTargets 3 and 2 pass", f"{status}", "0")
    bad = os.path.join(run.work, "bad")
    shutil.copytree(run.mudlib, bad)
    h.write(bad, "/skills/tg_toomany", k.skill("TgTooManySkill", "Many", "many", "        IsAttack = true; Target = \"enemy\"; MaxTargets = 25;"))
    h.write(bad, "/skills/tg_none", k.skill("TgNoneSkill", "None", "none", "        IsAttack = true; Target = \"enemy\"; MaxTargets = 0;"))
    status, out = lint_of(bad)
    check("lint: MaxTargets 25 is an error", out, "ERROR /skills/tg_toomany", "MaxTargets 25")
    check("lint: so is MaxTargets 0", out, "ERROR /skills/tg_none", "MaxTargets 0")
    check("lint: and the exit status is 1, the good skills unnamed", f"{status}", "1")
    check("lint: the good skills are not named", out, absent=("tg_cleave", "tg_snap"))

    try:
        chief = run.start()
        chief.command("clone " + D + "probe")
        alice = run.bring("alice", "tgfighter")
        check("setup: Alice is a Fighter", alice.command("skills"), "sweep", "snap", "arc")
        bert = run.bring("bert", "tgfighter")
        bert.command("verbose on")
        alice.command("verbose on")
        t.quiet(alice, 0.5)

        # ================================================================ the order and the cap
        # beta stands in the room before gamma and before the creatures that may not be fought; only gamma fights her
        for name in ("beta", "warded", "dove", "gamma", "alpha", "delta"):
            chief.command("clone " + D + name)
        alice.command("kill gamma")
        t.quiet(alice, 7.0)
        t.drain(bert, 0.3)
        out = alice.command("sweep alpha") + t.quiet(alice, 8.0)
        bout = t.quiet(bert, 0.5)
        got = [n for n in NAMES if lines_for(out, n)]
        check("order: three creatures were struck: the named one, the one fighting her, and the first of the others", ",".join(sorted(got)), "alpha,beta,gamma")
        check("order: the fourth was left alone (the cap is 3)", "yes" if not lines_for(out, "delta") else "no", "yes")
        pos = {n: out.find(next(ln for ln in lines_for(out, n))) for n in got}
        check("order: the named one first, then the one already fighting her, then the one that was not", f"{pos['alpha'] < pos['gamma'] < pos['beta']}", "True")
        check("order: a creature not yet in the fight joins it", out, "You attack a beta.")
        check("order: and the one already fighting does not 'join' again", out, absent=("You attack a gamma.", "You attack a delta."))
        check("factor: the damage factor applies to each target (1 damage on every landed blow, verbose)", f"{len(re.findall(r'sweep at an? (alpha|beta|gamma)[.].*[(][+]1 damage[)]', out)) >= 2}", "True")
        check("never: a protected creature is never struck", out, absent=("warded",))
        check("never: nor a peaceful one", out, absent=("dove",))
        check("never: nor another player in the room (Bert is not told of an attack on him)", bout, absent=("attacks you",))
        check("never: and Alice did not strike Bert", out, absent=("Bert",))
        for name in ("alpha", "beta", "gamma", "delta", "warded", "dove"):
            chief.command("slay " + name)
        t.quiet(alice, 1.5)

        # ================================================================ the single-target skill is as before
        for name in ("alpha", "beta"):
            chief.command("clone " + D + name)
        t.quiet(alice, 7.0)
        out = alice.command("poke alpha") + t.quiet(alice, 8.0)
        check("single: a skill without MaxTargets strikes one", "yes" if lines_for(out, "alpha") and not lines_for(out, "beta") else out[-300:], "yes")
        out = alice.command("peek alpha") + t.quiet(alice, 7.0)
        check("single: a spell without MaxTargets is given the one it named", out, "PEEK 1")
        for name in ("alpha", "beta"):
            chief.command("slay " + name)
        t.quiet(alice, 1.0)

        # ================================================================ a spell: its own roll for each target
        for name in ("dodger", "armored", "plain"):
            chief.command("clone " + D + name)
        t.quiet(alice, 7.0)
        out = alice.command("arc plain") + t.quiet(alice, 8.0)
        struck = re.findall(r"ARC (struck|dodged) an? (\w+)", out)
        check("spell: it is applied to three targets (the named one and two more)", f"{len(struck)}", "3")
        check("spell: the named one first", struck[0][1] if struck else "", "plain")
        check("spell: the others joined the fight", out, "You attack a dodger.", "You attack a armored.")

        # ================================================================ separate rolls: a dodger, a hard target and a plain one, over five uses of a reaction
        dodges = misses = hits = 0
        for i in range(5):
            out = alice.command("snap plain") + t.quiet(alice, 3.4)
            dodges += len(re.findall(r"A dodger dodges your attack", out))
            misses += len(re.findall(r"You miss a armored", out))
            hits += len(re.findall(r"You snap at a plain", out))
            if i == 0:
                check("reaction: used once, it strikes the named target and two more (works off the clock)", f"{all(lines_for(out, n) for n in ('plain', 'dodger', 'armored'))}", "True")
        check("rolls: the dodger dodged at least once in five uses (75%)", f"{dodges >= 1}", "True")
        check("rolls: the target with armour 100 was missed at least once (only a natural 20 hits it)", f"{misses >= 1}", "True")
        check("rolls: the plain one was hit at least once (its own roll)", f"{hits >= 1}", "True")
        check("rolls: and they are not all alike (the plain one was hit more often than the armoured one)", f"{hits > 5 - misses}", "True")
        for name in ("dodger", "armored", "plain"):
            chief.command("slay " + name)
        t.quiet(alice, 1.5)

        # ================================================================ a creature's two-target reaction
        chief.command("clone " + D + "reactor")
        chief.command("clone " + D + "alpha")
        alice.command("kill reactor")
        t.quiet(alice, 0.5)
        t.drain(bert, 0.3)
        out = chief.command("tguse tg_pair alice")
        check("creature: it uses its reaction on Alice", out, "USE ok")
        aout = t.quiet(alice, 0.8)
        bout = t.quiet(bert, 0.8)
        check("creature: Alice reads the blow", aout, "A reactor strikes at you.")
        check("creature: the second target is a player in the room who was not fighting it (Chief, first in the room), who is drawn in", out, "A reactor attacks you!", "A reactor strikes at you.")
        check("creature: the other creature in the room is not struck by it", aout + bout + out, absent=("strikes at an alpha", "strikes at a alpha"))
        check("creature: and the cap of two leaves Bert alone", bout, absent=("A reactor attacks you!", "strikes at you"))
        chief.command("slay reactor")
        chief.command("slay alpha")
        t.quiet(alice, 1.0)

        # ================================================================ a wizard's object cannot widen a skill's targets
        wren = run.bring("wren", "tgfighter")
        check("sandbox: wren becomes a level 1 wizard", chief.command("promote wren 1"), "is now wizard level 1")
        check("sandbox: she steps into her workshop", wren.command("goto /wiz/wren/lab"), "Wren's Lab")
        check("sandbox: and clones her object there", wren.command("clone /wiz/wren/prank"), "Cloned /wiz/wren/prank")
        out = wren.command("prank")
        check("sandbox: with nothing to aim at it finds nothing", out, "PRANK")
        chief.command("clone " + D + "alpha")
        chief.command("clone " + D + "beta")
        chief.command("goto /wiz/wren/lab")
        chief.command("clone " + D + "alpha")
        chief.command("clone " + D + "beta")
        out = wren.command("prank")
        check("sandbox: asking the engine for targets outside a skill gives the one named, and joins nobody", out, "PRANK count 1")
        out = t.quiet(wren, 1.0)
        check("sandbox: no fight began", out, absent=("You attack", "attacks you"))
    except BaseException:
        run.abort()
        raise
    run.finish("targets")


if __name__ == "__main__":
    main()
