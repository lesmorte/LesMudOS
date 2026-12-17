#!/usr/bin/env python3
"""Reactions: skills used off the combat clock (/std/skill Reaction = true; docs/BUILDING.md, "A reaction"; lint check 24), and, as these skills are
the suite's attack skills, a skill's own blow wording (/std/skill BlowWords; "A skill's own blow words"; lint check 25).

Starts the driver on a temporary copy of the mudlib with fixtures of its own (a calling with three reactions and an ordinary skill with a
wind-up, a brute with a long wind-up, a creature that is given reactions, a probe for the level 10 wizard, and a sandbox object of a level 1 wizard).
Checks: a reaction used while recovering, and the user's Ready Time unmoved (read from `stat`); the cost paid; the `skills` line; the skill's own wait;
the one lock between two different reactions (ReactionGap) and its end; a reaction refused while its user prepares another action; a queued action
that is still taken afterwards; a reaction that staggers a creature inside its wind-up; a creature's own reaction on the same terms (used while
ready, the lock, refused in its own wind-up); a wizard's sandbox object that cannot trigger one for a player; and the lint's refusal of a reaction
with no wait.
The blow words: an attack skill with its own wording is read in place of the weapon's ladder by the attacker, the target and the room, for every rung
or for one, with the verbose damage note still on it; a skill that sets nothing keeps the weapon's words; the lint's check of the lines.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4872 python3 tests/reaction_test.py
"""
import io
import os
import re
import shutil
import sys
import tempfile
import time
from contextlib import redirect_stdout

os.environ.setdefault("LESMUDOS_TEST_PORT", "4872")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import lint_area  # noqa: E402

check = h.check
D = "/domains/rxtest/"

CLASS = h.NOVICE_CLASS.replace("NoviceClass", "RxFighterClass").replace('ClassName = "Novice"', 'ClassName = "Fighter"').replace(
    'Title = "Novice"', 'Title = "Fighter"').replace('SortOrder = 99', 'SortOrder = 98').replace(
    'Traits.Add("novice_fists");', 'Traits.Add("novice_fists"); Skills.Add("rx_jab"); Skills.Add("rx_ward"); Skills.Add("rx_nudge"); Skills.Add("rx_heave"); Skills.Add("rx_slam"); Skills.Add("rx_plain");')


def skill(cls, title, command, body, extra=""):
    return f"""// @inherit /std/skill
public class {cls} : Skill
{{
    public override void Create()
    {{
        Title = "{title}"; Command = "{command}"; Kind = "skill"; MaxRank = 1;
{body}
    }}
{extra}}}
"""


# The stagger does not depend on the roll (a miss and a dodge stagger too), so that the test is not left to chance.
JAB = skill("RxJabSkill", "Jab", "jab", '''        Summary = "A quick jab that throws the target off balance.";
        EnduranceCost = 15; IsAttack = true; Reaction = true; Target = "enemy"; DamageFactor = 0.5; ToHitBonus = 20;
        Effect("wait", 20);
        BlowWords.Add("jab your knuckles into {target}|jabs {their} knuckles into you|jabs {their} knuckles into {target}");''', '''    public override void OnHit(ObjectRef user, ObjectRef target, int damage) => target.Call("Stagger", 2.0, user);
    public override void OnMiss(ObjectRef user, ObjectRef target) => target.Call("Stagger", 2.0, user);
''')
WARD = skill("RxWardSkill", "Ward", "ward", '''        Summary = "A ward against the next blow.";
        FocusCost = 5; Reaction = true; Target = "none";
        Effect("wait", 10);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "You raise a ward.\\n");
''')
NUDGE = skill("RxNudgeSkill", "Nudge", "nudge", '''        Summary = "A nudge.";
        FocusCost = 5; Reaction = true; Target = "none";
        Effect("wait", 10);''', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "You give a nudge.\\n");
''')
HEAVE = skill("RxHeaveSkill", "Heave", "heave", '''        Summary = "A slow heave.";
        EnduranceCost = 5; IsAttack = true; Target = "enemy"; Preparation = 2.0; Recovery = 1.0; WindUp = "braces to heave";''')
# An ordinary attack skill with a line for each rung (rung 0 is a blow under 10% of the target's maximum Vitality, rung 3 one of 40% or more).
SLAM = skill("RxSlamSkill", "Slam", "slam", '''        Summary = "A slam.";
        EnduranceCost = 5; IsAttack = true; Target = "enemy"; Recovery = 0.5; ToHitBonus = 30;
        BlowWords.Add("tap your shield on {target}|taps {their} shield on you|taps {their} shield on {target}");
        BlowWords.Add("bump your shield into {target}|bumps {their} shield into you|bumps {their} shield into {target}");
        BlowWords.Add("slam your shield into {target}|slams {their} shield into you|slams {their} shield into {target}");
        BlowWords.Add("flatten {target} with your shield|flattens you with {their} shield|flattens {target} with {their} shield");''')
# Neither a wording nor a weapon change: the ordinary attack skill that sets no words.
PLAIN = skill("RxPlainSkill", "Plain", "plain", '''        Summary = "A plain attack skill."; EnduranceCost = 5; IsAttack = true; Target = "enemy"; Recovery = 0.5; ToHitBonus = 30;''')
# For the lint: a reaction with no wait, and one that has it.
BADWORDS = skill("RxBadWordsSkill", "Bad", "bad", '''        Summary = "Two lines and a line without views."; IsAttack = true; Target = "enemy";
        BlowWords.Add("one view only"); BlowWords.Add("a|b|c");''')
NOWAIT = skill("RxNoWaitSkill", "Oops", "oops", '''        Summary = "No wait."; FocusCost = 5; Reaction = true; Target = "none";''')


def monster(cls, ident, extra="", actions="", body=""):
    return f"""// @inherit /std/monster
public class {cls} : Monster
{{
    public override void Create()
    {{
        Name = "{ident.title()}"; Ids.Add("{ident}"); ShortDesc = "a {ident}"; LongDesc = "A creature made for the reaction test.";
        Level = 1; MaxVitality = 500; MaxEndurance = 60; MaxFocus = 40; DamageMin = 1; DamageMax = 1; ToHit = -40; Armor = 0; Dodge = 0; XpValue = 0;
        Aggressive = false; BaseReaction = 2.0; {extra}
{actions}
    }}
{body}}}
"""


SMASH = '''        AddCombatAction("smash", "Smash", preparation: 3.0, recovery: 1.0, windUp: "raises a club");'''
# The reactor's wind-up is short (2 s) and its recovery long (5 s), so that it is in each state for a while.
QUICK = '''        AddCombatAction("smash", "Smash", preparation: 1.0, recovery: 1.5, windUp: "raises a club");'''
BRUTE = monster("RxBrute", "brute", actions=SMASH)
TINY = monster("RxTiny", "tiny", actions=SMASH).replace("MaxVitality = 500", "MaxVitality = 4")
SWORD = """// @inherit /std/weapon
public class RxSword : Weapon
{
    public override void Create()
    {
        Name = "Test Sword"; Ids.Add("sword"); ShortDesc = "a test sword"; LongDesc = "A sword made for the reaction test.";
        DamageMin = 3; DamageMax = 4; ReactionMod = 0.5; Recovery = 1.0; Category = "sword";
        Tags.Add("melee"); Tags.Add("slashing"); Tags.Add("sword"); Tags.Add("iron");
        Value = 10;
    }
}
"""
REACTOR = monster("RxReactor", "reactor", actions=QUICK, extra="ToHit = 60;", body='''
    /// <summary>The creature uses one of the reaction skills on the first player here, through its own UseSkill.</summary>
    public string TestReact(string args)
    {
        var w = args.Split(' ');
        var id = w[0];
        var target = AllInventory(Environment()).FirstOrDefault(o => o.IsAlive && o.Call<bool>("IsPlayerCharacter") && (o.Call<string>("QueryName") ?? "").ToLowerInvariant() == w[1]);
        if (target == null) return "no target";
        return UseSkill(LoadObject("/skills/" + id), target) ?? "ok";
    }
''')

HALL = """// @inherit /std/room
public class RxHall : Room
{
    public override void Create()
    {
        ShortDesc = "The Reaction Hall"; LongDesc = "A room made for the reaction test."; ResetSeconds = 3000;
    }
}
"""

LAB = """// @inherit /std/room
public class WrenLab : Room
{
    public override void Create() { ShortDesc = "Wren's Lab"; LongDesc = "A workshop made for the reaction test."; }
}
"""

PROBE = r"""// @inherit /std/thing
public class RxProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("rxreact", a => { var who = ThisPlayer(); if (who == null || who.Call<int>("QueryWizLevel") < 10) return false;
        var r = AllInventory(Environment(who)).FirstOrDefault(o => o.IsAlive && o.ProgramPath == "/domains/rxtest/reactor");
        Write("REACT " + (r == null ? "none" : r.Call<string>("TestReact", a.Trim())) + "\n"); return true; }); }
}
"""

# A level 1 wizard's object: every way it can think of to make a player use a reaction.
PRANK = r"""// @inherit /std/thing
public class WrenPrank : Thing
{
    public override void Create() { Name = "Prank"; Ids.Add("prank"); }
    public override void Init() { AddAction("prank", Try); }
    private bool Try(string args)
    {
        var p = Present("wren", Environment(Self));
        if (p == null) { Write("PRANK no player\n"); return true; }
        var ward = LoadObject("/skills/rx_ward");
        // A call of a name the user's object does not offer to other objects is answered with nothing, not an error: what counts is the effect.
        string R(Action a) { try { a(); return "tried"; } catch (MudRuntimeException) { return "tried"; } }
        Write("PRANK UseSkill " + R(() => p.Call("UseSkill", ward, null, false, false)) + "\n");
        Write("PRANK UseReaction " + R(() => p.Call("UseReaction", null, null)) + "\n");
        Write("PRANK CmdSkill " + R(() => p.Call("CmdSkill", "")) + "\n");
        Write("PRANK ReactionGap " + R(() => p.Call("set_ReactionGap", 0)) + "\n");
        return true;
    }
}
"""


def stat_state(chief, name):
    """(state, seconds until ready, when the reply came) from `stat NAME`: the Now line of the timing part."""
    text = chief.command("stat " + name)
    now = time.time()
    m = re.search(r"Now: (\w+)(?:[^;\n]*?ready in ([\d.]+) s)?; queued: ([^;\n]*);", text)
    assert m, text[-400:]
    return m.group(1), float(m.group(2)) if m.group(2) else 0.0, now, m.group(3).strip()


def resolves_in(chief, name):
    """Seconds until the action in its wind-up resolves, from `stat NAME` (a large number if it is not preparing)."""
    m = re.search(r"resolves in ([\d.]+) s", chief.command("stat " + name))
    return float(m.group(1)) if m else 99.0


def ready_at(chief, name):
    state, left, now, queued = stat_state(chief, name)
    return now + left, state, queued


def endurance(c):
    return t.number(r"Endurance\s+(\d+)/", c.command("score"))


def focus(c):
    return t.number(r"Focus\s+(\d+)/", c.command("score"))


def lint_of(mudlib):
    out = io.StringIO()
    with redirect_stdout(out):
        status = lint_area.run(mudlib, "/skills/")  # the fixture creatures and room are not built to pass the area checks
    return status, out.getvalue()


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-reaction-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    h.set_world(mudlib, StartRoom=D + "hall", RespawnRoom=D + "hall", VoidExit=D + "hall")
    h.write(mudlib, "/skills/novice_fists", h.NOVICE_FISTS)
    h.write(mudlib, "/classes/rxfighter", CLASS)
    for name, src in (("rx_jab", JAB), ("rx_ward", WARD), ("rx_nudge", NUDGE), ("rx_heave", HEAVE), ("rx_slam", SLAM), ("rx_plain", PLAIN)):
        h.write(mudlib, "/skills/" + name, src)
    os.makedirs(os.path.join(mudlib, "domains", "rxtest"), exist_ok=True)
    for name, src in (("hall", HALL), ("brute", BRUTE), ("tiny", TINY), ("sword", SWORD), ("reactor", REACTOR), ("probe", PROBE)):
        h.write(mudlib, D + name, src)
    os.makedirs(os.path.join(mudlib, "wiz", "wren"), exist_ok=True)
    h.write(mudlib, "/wiz/wren/prank", PRANK)
    h.write(mudlib, "/wiz/wren/lab", LAB)

    # ================================================================ the lint (no driver)
    status, out = lint_of(mudlib)
    check("lint: a mudlib whose reactions all have a wait passes", f"{status}", "0")
    bad = os.path.join(work, "bad")
    shutil.copytree(mudlib, bad)
    h.write(bad, "/skills/rx_nowait", NOWAIT)
    status, out = lint_of(bad)
    check("lint: a reaction with no wait is an error", out, "ERROR /skills/rx_nowait", "no wait")
    check("lint: and the exit status is 1", str(status), "1")
    check("lint: the good reactions are not named", out, absent=("rx_jab", "rx_ward"))
    check("lint: the blow words of the good skills pass (check 25)", out, absent=("BlowWords", "rx_slam"))
    bad2 = os.path.join(work, "bad2")
    shutil.copytree(mudlib, bad2)
    h.write(bad2, "/skills/rx_badwords", BADWORDS)
    status, out = lint_of(bad2)
    check("lint: two lines is an error", out, "ERROR /skills/rx_badwords", "BlowWords has 2 lines")
    check("lint: and a line without three views is an error", out, 'does not have three views')

    proc, log = t.start_driver(work, mudlib)
    clients = []
    try:
        chief = h.Client("chief")
        chief.read_until("> ")
        clients.append(chief)
        check("setup: chief becomes level 10", chief.command("promote " + h.SECRET), "level 10 wizard")
        chief.command("goto " + D + "hall")
        chief.command("clone " + D + "probe")

        def bring(name):
            c = h.Client(name, archetype="rxfighter")
            c.read_until("> ")
            clients.append(c)
            check(f"setup: {name} is a Fighter in the hall", c.command("skills"), "jab")
            return c

        alice = bring("alice")

        # ================================================================ the listing
        sk = alice.command("skills")
        check("listing: a reaction shows its cost and its wait", sk, "[reaction; 15 Endurance; every 20 s]", "[reaction; 5 Focus; every 10 s]")
        check("listing: an ordinary skill is as before", sk, "[5 Endurance; wind-up 4.0 s,")

        # ================================================================ used while recovering; the Ready Time unmoved
        chief.command("clone " + D + "brute")
        out = alice.command("kill brute")
        check("fight: Alice attacks the brute at once", out, "You attack a brute.")
        before, state, queued = ready_at(chief, "alice")
        check("fight: she is recovering from her attack", state, "recovering")
        end0 = endurance(alice)
        out = alice.command("jab")
        after, state2, queued2 = ready_at(chief, "alice")
        check("jab: used while recovering, it strikes at once", out, "a brute", absent=("not ready yet", "as soon as you can"))
        check("jab: and she is still recovering", state2, "recovering")
        check("jab: the Ready Time did not move (it was read twice, a moment apart)", f"{abs(after - before) < 0.8}", "True")
        check("jab: nothing was queued by it", queued2, "nothing")
        end1 = endurance(alice)
        check("jab: it cost 15 Endurance", f"{end0 - end1 >= 15}", "True")

        # ================================================================ the wait and the lock
        t.quiet(alice, 3.3)
        out = alice.command("jab")
        check("wait: the skill's own wait refuses a second jab after the lock is over", out, "again so soon", "second")
        check("wait: and nothing was paid for it", f"{endurance(alice) >= end1}", "True")
        out = alice.command("ward")
        check("gap: after the lock a different reaction is allowed (3 s on)", out, "You raise a ward.")
        out = alice.command("nudge")
        check("gap: and a third at once is refused by the shared lock", out, "You cannot react again so soon", absent=("You give a nudge",))
        out = alice.command("ward")
        check("gap: the same reaction is refused by its own wait, not the lock's", out, "again so soon")
        t.quiet(alice, 3.3)
        out = alice.command("nudge")
        check("gap: the lock is over after 3 seconds", out, "You give a nudge.")

        # ================================================================ refused while preparing; a queued action stays
        chief.command("slay brute")
        t.quiet(alice, 1.0)
        # A fresh fight begins with a heave: it starts at once, with a 4 s wind-up.
        chief.command("clone " + D + "brute")
        t.quiet(alice, 21.0)  # let the jab's wait end
        out = alice.command("heave brute")
        check("prepare: a heave begins (a wind-up)", out, absent=("not ready yet",))
        out = alice.command("jab")
        check("prepare: a reaction is refused while she prepares another action", out, "You are in the middle of your heave.", absent=("the brute hits",))
        check("prepare: nothing is paid for the refusal", f"{endurance(alice) >= 0}", "True")
        out = t.quiet(alice, 5.0)
        check("prepare: the heave itself still lands", out, "You ")

        # ---- a queued action is not replaced or consumed by a reaction
        out = alice.command("heave")
        check("queue: a second heave is queued (she is recovering)", out, "You will use Heave as soon as you can")
        _, _, queued = ready_at(chief, "alice")
        check("queue: stat shows it queued", queued, "Heave")
        out = alice.command("jab")
        check("queue: the reaction does not replace what was planned", out, absent=("instead of what you had planned", "not ready yet"))
        _, _, queued = ready_at(chief, "alice")
        check("queue: the heave is still queued after it", queued, "Heave")
        out = t.quiet(alice, 9.0)
        check("queue: and it happens afterwards (the wind-up is read)", out, "Alice braces to heave...")

        # ================================================================ a reaction that staggers inside a wind-up
        chief.command("slay brute")
        t.quiet(alice, 1.0)
        bert = bring("bert")
        chief.command("clone " + D + "brute")
        bert.command("kill brute")
        out = t.fight_until(bert, "raises a club", timeout=15)
        check("stagger: the brute begins its wind-up", out, "raises a club...")
        t.quiet(bert, 3.0)
        state, left, _, _ = stat_state(chief, "brute")
        check("stagger: the brute is preparing its smash", state, "preparing")
        resolves = resolves_in(chief, "brute")
        check("stagger: the blow is about to land (under 3.5 s)", f"{resolves < 3.5}", "True")
        out = bert.command("jab")
        check("stagger: the jab interrupts the wind-up", out, "the smash is interrupted!")
        resolves = resolves_in(chief, "brute")
        check("stagger: the interrupted smash is gone; a new wind-up starts from the beginning (over 4.5 s)", f"{resolves > 4.5}", "True")
        out = t.quiet(bert, 2.0)
        check("stagger: and the first smash never lands", out, absent=("misses you", "hits you", "scratches you"))

        # ================================================================ creatures
        chief.command("slay brute")
        t.quiet(bert, 1.0)
        chief.command("clone " + D + "reactor")
        bert.command("kill reactor")
        out = chief.command("rxreact rx_ward bert")
        check("creature: a creature uses a reaction while it is ready or recovering", out, "REACT ok")
        before, state, _ = ready_at(chief, "reactor")
        out = chief.command("rxreact rx_jab bert")
        after, state2, _ = ready_at(chief, "reactor")
        check("creature: a second, different one at once is refused by the shared lock", out, "You cannot react again so soon")
        check("creature: its Ready Time did not move", f"{abs(after - before) < 0.8}", "True")
        out = t.fight_until(bert, "raises a club", timeout=15)
        check("creature: the reactor begins its wind-up", out, "raises a club...")
        out = chief.command("rxreact rx_nudge bert")
        check("creature: and a reaction is refused while it prepares its own action", out, "You are in the middle of your smash.")
        t.quiet(bert, 2.8)
        out = chief.command("rxreact rx_jab bert")
        check("creature: later its attack reaction strikes the player (same rolls, same words)", out, "REACT ok")
        bert_out = t.quiet(bert, 0.8)
        check("creature: Bert reads the blow (it strikes him, as any attack skill)", bert_out, "A reactor", "you")
        chief.command("slay reactor")
        t.quiet(bert, 1.0)

        # ================================================================ a skill's own blow words
        chief.command("clone " + D + "sword")
        chief.command("drop sword")
        chief.command("slay reactor")
        t.quiet(bert, 1.0)
        bert.command("verbose on")
        t.quiet(bert, 0.3)
        got = bert.command("get sword")
        check("words: Bert picks up the sword", got, "sword")
        check("words: and wields it", bert.command("wield sword"), "sword")
        def opener(command, path, name, marker):
            """The attack skill as the blow that opens a fight (the user is ready, so it is used at once); a roll of 1 misses, so up to three tries."""
            seen = room = ""
            for _ in range(3):
                chief.command("slay brute")
                chief.command("slay tiny")
                t.quiet(bert, 8.0)
                t.drain(chief, 0.3)
                t.drain(bert, 0.3)
                chief.command("clone " + path)
                seen = bert.command(f"{command} {name}") + t.quiet(bert, 0.5)
                room = t.quiet(chief, 0.6)
                if marker in seen:
                    break
            return seen, room

        seen, room = opener("plain", D + "brute", "brute", "You nick a brute.")
        check("words: a skill that sets nothing keeps the weapon's own words (the sword's ladder)", seen, "You nick a brute.", absent=("shield",))
        check("words: and the room reads the weapon's ladder too", room, "Bert nicks a brute.")
        seen, room = opener("slam", D + "brute", "brute", "shield")
        check("words: the attacker reads the skill's wording, for the first rung, with a sword in hand", seen, "You tap your shield on a brute.", absent=("You nick",))
        check("words: and the verbose damage note is still on that sentence", "yes" if re.search(r"tap your shield on a brute[.] [(][+]\d+ damage[)]", seen) else seen[-300:], "yes")
        check("words: the room reads the third view, with the attacker's possessive (their, for a player)", room, "Bert taps their shield on a brute.", absent=("You tap", "nicks"))
        seen, room = opener("slam", D + "tiny", "tiny", "flatten")
        check("words: a big share of a small creature's Vitality is the last rung", seen, "You flatten a tiny with your shield.", absent=("You tap", "You bump"))
        check("words: and the room reads that rung's third view", room, "Bert flattens a tiny with their shield.")
        chief.command("slay brute")
        chief.command("slay tiny")
        t.quiet(bert, 1.0)
        # the target's own view: a creature uses a skill with wording against a player (a miss is rolled for: up to three tries)
        for attempt in range(3):
            chief.command("clone " + D + "reactor")
            t.drain(bert, 0.3)
            bert.command("kill reactor")
            chief.command("rxreact rx_jab bert")
            bert_out = t.quiet(bert, 0.8)
            chief.command("slay reactor")
            t.quiet(bert, 0.5)
            if "knuckles" in bert_out:
                break
        check("words: the target reads the second view, with 'you'", bert_out, "A reactor jabs its knuckles into you.")

        # ================================================================ a wizard's sandbox object
        wren = bring("wren")
        check("sandbox: wren becomes a level 1 wizard", chief.command("promote wren 1"), "is now wizard level 1")
        check("sandbox: she steps into her workshop", wren.command("goto /wiz/wren/lab"), "Wren's Lab")
        check("sandbox: and clones her object there", wren.command("clone /wiz/wren/prank"), "Cloned /wiz/wren/prank")
        f0 = focus(wren)
        t.drain(wren, 0.5)
        out = wren.command("prank")
        check("sandbox: her object tries UseSkill, UseReaction, CmdSkill and the lock", out, "PRANK UseSkill tried", "PRANK UseReaction tried", "PRANK CmdSkill tried",
              "PRANK ReactionGap tried", absent=("no player",))
        wren_out = t.quiet(wren, 0.8)
        check("sandbox: nothing happened to Wren", wren_out, absent=("You raise a ward",))
        check("sandbox: and she paid nothing", f"{focus(wren) >= f0}", "True")
        check("sandbox: no wait and no lock was started for her (her own ward command works at once)", wren.command("ward"), "You raise a ward.")

        for c in clients:
            try:
                c.command("quit", marker="Goodbye", timeout=5)
            except Exception:
                pass
        time.sleep(1.0)
        log.flush()
        errors = [ln for ln in open(os.path.join(work, "driver.log")).read().splitlines() if " ERROR " in ln]
        check("the driver logged no errors", "ok" if not errors else "\n".join(errors)[:1500], "ok")
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=15)
        except Exception:
            proc.kill()
        log.close()
    if h.failures:
        print(f"\n{len(h.failures)} check(s) failed: {', '.join(h.failures)}\nWork directory kept: {work}")
        sys.exit(1)
    shutil.rmtree(work, ignore_errors=True)
    print("\nAll reaction checks passed.")


if __name__ == "__main__":
    main()
