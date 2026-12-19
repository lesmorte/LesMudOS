#!/usr/bin/env python3
"""The percentages of the three resources (docs/BUILDING.md, "Trait hooks"): vitality_max_pct, endurance_max_pct, focus_max_pct and
vitality_regen_pct, endurance_regen_pct, focus_regen_pct, from a trait and from a timed effect.

Starts the driver on a temporary copy of the mudlib with fixtures of its own: a bare calling, a calling whose trait carries the three maximum keys, one
whose trait carries the three regeneration keys, and a probe (an object in the test domain) that adds an effect, fills or sets the resources, hurts the
character and prints the three regeneration rates.
Checks: each key on a trait and on a timed effect; the new maximum shown by `score` and the prompt at once; a falling maximum clamps the current value
(an effect that ends); a rising one does not raise it; a negative value, and one that would take the maximum under 1; regeneration measured over a few
ticks with and without the mod; the lint's range for the six keys.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=7300 python3 tests/resource_mods_test.py
"""
import io
import os
import re
import shutil
import sys
from contextlib import redirect_stdout

os.environ.setdefault("LESMUDOS_TEST_PORT", "7300")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import lint_area  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402

MAXES = k.trait("RmMaxTrait", "Bulk", '        Mods["vitality_max_pct"] = 50; Mods["endurance_max_pct"] = -50; Mods["focus_max_pct"] = 100;')
REGENS = k.trait("RmRegenTrait", "Flow", '        Mods["vitality_regen_pct"] = 100; Mods["endurance_regen_pct"] = 100; Mods["focus_regen_pct"] = 100;')
PLAIN = k.calling("RmPlainClass", "rmplain")
BULKY = k.calling("RmBulkyClass", "rmbulky", traits=("rm_max",))
FLOWING = k.calling("RmFlowingClass", "rmflowing", traits=("rm_regen",))
PROBE = """// @inherit /std/thing
public class RmProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override void Init()
    {
        AddAction("rmfx", a => { var w = a.Trim().Split(' '); ThisPlayer()!.Call("AddEffect", "rm_fx", "Test", int.Parse(w[2]), w[0] + "=" + w[1], 1.0, 0); Write("FX\\n"); return true; });
        AddAction("rmfill", a => { ThisPlayer()!.Call("FillResources"); ThisPlayer()!.Call("Heal", 100000); Write("FILLED\\n"); return true; });
        AddAction("rmset", a => { var w = a.Trim().Split(' '); ThisPlayer()!.Call("SetResources", int.Parse(w[0]), int.Parse(w[1])); Write("SET\\n"); return true; });
        AddAction("rmhurt", a => { ThisPlayer()!.Call("TakeDamage", int.Parse(a.Trim()), null); Write("HURT\\n"); return true; });
        AddAction("rmrates", a => { var p = ThisPlayer()!;
            Write("RATES " + (long)Math.Round(p.Call<double>("QueryVitalityRegen") * 10000) + " " + (long)Math.Round(p.Call<double>("QueryEnduranceRegen") * 10000) + " " + (long)Math.Round(p.Call<double>("QueryFocusRegen") * 10000) + "\\n"); return true; });
    }
}
"""


def gauges(c):
    """(vitality, max, endurance, max, focus, max) from score."""
    text = c.command("score")
    m = re.search(r"Vitality\s+(\d+)/(\d+)\s+Endurance\s+(\d+)/(\d+)\s+Focus\s+(\d+)/(\d+)", text)
    assert m, text
    return tuple(int(x) for x in m.groups())


def rates(c):
    m = re.search(r"RATES (\d+) (\d+) (\d+)", c.command("rmrates"))
    assert m
    return tuple(int(x) / 10000.0 for x in m.groups())


def pct(value, p):
    """The engine's rounding: half away from zero, never under 1."""
    import math
    x = value * (1 + p / 100.0)
    return max(1, int(math.floor(x + 0.5)))


def main():
    run = k.Run("resmods")
    run.write("/classes/rmplain", PLAIN)
    run.write("/classes/rmbulky", BULKY)
    run.write("/classes/rmflowing", FLOWING)
    run.write("/skills/rm_max", MAXES)
    run.write("/skills/rm_regen", REGENS)
    run.write(D + "probe", PROBE)
    try:
        chief = run.start()
        chief.command("clone " + D + "probe")
        plain = run.bring("pearl", "rmplain")
        bulky = run.bring("bruno", "rmbulky")
        flowing = run.bring("flora", "rmflowing")
        for c in (plain, bulky, flowing):
            c.command("verbose on")
        base = gauges(plain)
        bv, be, bf = base[1], base[3], base[5]
        check("setup: the bare character's maxima are above 10 so that the percentages show", f"{min(bv, be, bf) > 10}", "True")

        # ---- the maximums from a trait
        g = gauges(bulky)
        check("trait: vitality_max_pct 50 raises the maximum Vitality", f"{g[1]}", f"{pct(bv, 50)}")
        check("trait: endurance_max_pct -50 lowers the maximum Endurance", f"{g[3]}", f"{pct(be, -50)}")
        check("trait: focus_max_pct 100 doubles the maximum Focus", f"{g[5]}", f"{pct(bf, 100)}")
        check("trait: a character who is full is at the new maximum for the resources that fell (clamped)", f"{g[2]}", f"{g[3]}")
        bulky.command("rmfill")
        g = gauges(bulky)
        check("trait: filled, they are at the new maxima", f"{g[0]} {g[2]} {g[4]}", f"{g[1]} {g[3]} {g[5]}")
        check("trait: the prompt shows the new maxima", bulky.command("look"), f"({g[1]}/{g[1]}) ({g[3]}/{g[3]}) ({g[5]}/{g[5]})")
        check("unset: the bare character is unchanged", f"{gauges(plain)[1::2]}", f"{(bv, be, bf)}")

        # ---- a timed effect: each key, then its end
        for key, idx, value in (("vitality_max_pct", 1, 100), ("endurance_max_pct", 3, 50), ("focus_max_pct", 5, 200)):
            plain.command("rmfill")
            before = gauges(plain)
            plain.command(f"rmfx {key} {value} 6")
            during = gauges(plain)
            check(f"effect {key}: the maximum is new at once", f"{during[idx]}", f"{pct(before[idx], value)}")
            check(f"effect {key}: a rising maximum does not raise the current value", f"{during[idx - 1]}", f"{before[idx - 1]}")
            plain.command("rmfill")
            full = gauges(plain)
            check(f"effect {key}: filled, the current value is the new maximum", f"{full[idx - 1]}", f"{during[idx]}")
            t.quiet(plain, 7.0)
            after = gauges(plain)
            check(f"effect {key}: when it ends the maximum is back", f"{after[idx]}", f"{before[idx]}")
            check(f"effect {key}: and the current value is clamped to it", f"{after[idx - 1]}", f"{before[idx]}")

        # ---- negative values and the floor
        for key, idx in (("vitality_max_pct", 1), ("endurance_max_pct", 3), ("focus_max_pct", 5)):
            plain.command("rmfill")
            plain.command(f"rmfx {key} -30 20")
            g = gauges(plain)
            check(f"negative {key}: a third off, rounded", f"{g[idx]}", f"{pct(base[idx], -30)}")
            check(f"negative {key}: the current value follows it down", f"{g[idx - 1]}", f"{g[idx]}")
            plain.command(f"rmfx {key} -500 20")
            g = gauges(plain)
            check(f"negative {key}: never a maximum below 1", f"{g[idx]} {g[idx - 1]}", "1 1")
            plain.command("rmfx " + key + " 0 0")
        check("negative: ended, the maxima are back", f"{gauges(plain)[1::2]}", f"{(bv, be, bf)}")

        # ---- regeneration: the rates, then measured over ticks
        pr = rates(plain)
        fr = rates(flowing)
        for name, a, b in zip(("Vitality", "Endurance", "Focus"), pr, fr):
            check(f"regen trait: {name} regeneration is twice the bare character's", f"{abs(b - 2 * a) < 0.0006}", "True")
        for key, idx in (("vitality_regen_pct", 0), ("endurance_regen_pct", 1), ("focus_regen_pct", 2)):
            plain.command(f"rmfx {key} 50 30")
            r = rates(plain)
            check(f"effect {key}: that resource's rate is half again", f"{abs(r[idx] - 1.5 * pr[idx]) < 0.0006}", "True")
            check(f"effect {key}: the other two are not changed", f"{all(abs(r[i] - pr[i]) < 0.0006 for i in range(3) if i != idx)}", "True")
            plain.command(f"rmfx {key} -300 30")
            check(f"effect {key}: a very negative value stops it and never reverses it", f"{rates(plain)[idx]}", "0.0")
            plain.command(f"rmfx {key} 0 0")

        for c in (plain, flowing):
            c.command("rmset 0 0")
        t.quiet(plain, 20.0)
        gp = gauges(plain)
        gf = gauges(flowing)
        got_p = (gp[2], gp[4])
        got_f = (gf[2], gf[4])
        check("regen: over twenty seconds a bare character regains Endurance and Focus", f"{got_p[0] > 8 and got_p[1] > 4}", "True")
        check("regen: with endurance_regen_pct 100 and focus_regen_pct 100 about twice as much",
              f"{1.7 * got_p[0] <= got_f[0] <= 2.3 * got_p[0] and 1.6 * got_p[1] <= got_f[1] <= 2.4 * got_p[1]}", "True")
        for c in (plain, flowing):
            c.command("rmfill")
            c.command("rmhurt 20")
        v0p, v0f = gauges(plain)[0], gauges(flowing)[0]
        t.quiet(plain, 22.0)
        vp, vf = gauges(plain)[0] - v0p, gauges(flowing)[0] - v0f
        check("regen: Vitality returns, and with vitality_regen_pct 100 more of it", f"{vp >= 1 and vf >= vp + 1}", "True")
        # ---- the lint's range for the six keys (a copy of the mudlib with a trait that is out of range)
        bad = os.path.join(run.work, "bad")
        shutil.copytree(run.mudlib, bad)
        h.write(bad, "/skills/rm_wild", k.trait("RmWildTrait", "Wild", '        Mods["focus_max_pct"] = 5000; Mods["vitality_regen_pct"] = -150; Mods["endurance_max_pct"] = 20;'))
        out = io.StringIO()
        with redirect_stdout(out):
            status = lint_area.run(bad, "/skills/")
        check("lint: a percent outside -100 to 1000 is an error (check 26)", out.getvalue(), 'Mods["focus_max_pct"] = 5000: a percent from -100 to 1000',
              'Mods["vitality_regen_pct"] = -150: a percent from -100 to 1000', absent=("endurance_max_pct",))
        check("lint: and the exit status is 1", f"{status}", "1")
    except BaseException:
        run.abort()
        raise
    run.finish("resource mods")


if __name__ == "__main__":
    main()
