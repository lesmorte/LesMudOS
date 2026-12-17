#!/usr/bin/env python3
"""Fixtures shared by the suites of skill effects (targets_test, tick_test, oneshot_test, fork_test, skillconds_test): a test calling whose skills are named
by the suite, a skill and a creature written from a few lines, a hall to fight in, and the common start and end of a run.

The creatures are quiet (they strike for 1 at a long to-hit penalty) so that a test about a skill is not about its target's blows; a suite that needs
blows gives them a different ToHit or an action of its own.
"""
import os
import shutil
import sys
import tempfile
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check
D = "/domains/sktest/"


def calling(cls, ident, skills=(), traits=(), extra=""):
    """A calling (a copy of the bare test calling) that gives the skills and traits named, at once, with `extra` lines in its Create()."""
    src = h.NOVICE_CLASS.replace("NoviceClass", cls).replace('ClassName = "Novice"', f'ClassName = "{ident.title()}"').replace(
        'Title = "Novice"', f'Title = "{ident.title()}"').replace("SortOrder = 99", "SortOrder = 98")
    adds = "".join(f' Skills.Add("{s}");' for s in skills) + "".join(f' Traits.Add("{s}");' for s in traits)
    return src.replace('Traits.Add("novice_fists");', 'Traits.Add("novice_fists");' + adds + " " + extra)


def skill(cls, title, command, body, extra="", base="Skill", file="skill"):
    return f"""// @inherit /std/{file}
public class {cls} : {base}
{{
    public override void Create()
    {{
        Title = "{title}"; Command = "{command}"; Kind = "skill"; MaxRank = 1;
{body}
    }}
{extra}}}
"""


def trait(cls, title, body, extra=""):
    return f"""// @inherit /std/trait
public class {cls} : Trait
{{
    public override void Create()
    {{
        Title = "{title}"; Summary = "{title}.";
{body}
    }}
{extra}}}
"""


def monster(cls, ident, extra="", actions="", body="", vitality=500):
    return f"""// @inherit /std/monster
public class {cls} : Monster
{{
    public override void Create()
    {{
        Name = "{ident.title()}"; Ids.Add("{ident}"); ShortDesc = "a {ident}"; LongDesc = "A creature made for a skill test.";
        Level = 1; MaxVitality = {vitality}; MaxEndurance = 60; MaxFocus = 40; DamageMin = 1; DamageMax = 1; ToHit = -40; Armor = 0; Dodge = 0; XpValue = 0;
        Aggressive = false; Assist = false; BaseReaction = 2.0; {extra}
{actions}
    }}
{body}}}
"""


HALL = """// @inherit /std/room
public class SkHall : Room
{
    public override void Create()
    {
        ShortDesc = "The Skill Hall"; LongDesc = "A room made for a skill test."; ResetSeconds = 3000;
    }
}
"""

LAB = """// @inherit /std/room
public class WrenLab : Room
{
    public override void Create() { ShortDesc = "Wren's Lab"; LongDesc = "A workshop made for a skill test."; }
}
"""


def number_after(label, text, default=None):
    return t.number(label, text, default)


class Run:
    """A driver on a temporary copy of the mudlib. Use as: run = Run("targets"); run.write(...); run.start(); ...; run.finish("targets")."""

    def __init__(self, name):
        self.name = name
        self.work = tempfile.mkdtemp(prefix=f"lesmudos-{name}-")
        self.mudlib = os.path.join(self.work, "mudlib")
        h.copy_mudlib(self.mudlib)
        h.use_town(self.mudlib)
        h.set_world(self.mudlib, StartRoom=D + "hall", RespawnRoom=D + "hall", VoidExit=D + "hall")
        h.write(self.mudlib, "/skills/novice_fists", h.NOVICE_FISTS)
        os.makedirs(os.path.join(self.mudlib, "domains", "sktest"), exist_ok=True)
        os.makedirs(os.path.join(self.mudlib, "wiz", "wren"), exist_ok=True)
        self.write("/domains/sktest/hall", HALL)
        self.write("/wiz/wren/lab", LAB)
        self.clients = []
        self.proc = None
        self.log = None

    def write(self, path, src):
        h.write(self.mudlib, path, src)

    def start(self):
        self.proc, self.log = t.start_driver(self.work, self.mudlib)
        chief = h.Client("chief")
        chief.read_until("> ")
        self.clients.append(chief)
        check("setup: chief becomes level 10", chief.command("promote " + h.SECRET), "level 10 wizard")
        chief.command("goto " + D + "hall")
        self.chief = chief
        return chief

    def bring(self, name, archetype):
        c = h.Client(name, archetype=archetype)
        c.read_until("> ")
        self.clients.append(c)
        return c

    def finish(self, label):
        for c in self.clients:
            try:
                c.command("quit", marker="Goodbye", timeout=5)
            except Exception:
                pass
        time.sleep(1.0)
        if self.log:
            self.log.flush()
        errors = [ln for ln in open(os.path.join(self.work, "driver.log")).read().splitlines() if " ERROR " in ln]
        check("the driver logged no errors", "ok" if not errors else "\n".join(errors)[:1500], "ok")
        if self.proc:
            self.proc.terminate()
            try:
                self.proc.wait(timeout=15)
            except Exception:
                self.proc.kill()
            self.log.close()
        if h.failures:
            print(f"\n{len(h.failures)} check(s) failed: {', '.join(h.failures)}\nWork directory kept: {self.work}")
            sys.exit(1)
        shutil.rmtree(self.work, ignore_errors=True)
        print(f"\nAll {label} checks passed.")

    def abort(self):
        """Stop the driver after an exception (the suite re-raises)."""
        if self.proc:
            self.proc.terminate()
            try:
                self.proc.wait(timeout=15)
            except Exception:
                self.proc.kill()
            self.log.close()


def vitality(c):
    return t.number(r"Vitality\s+(\d+)/", c.command("score"))


def endurance(c):
    return t.number(r"Endurance\s+(\d+)/", c.command("score"))


def focus(c):
    return t.number(r"Focus\s+(\d+)/", c.command("score"))
