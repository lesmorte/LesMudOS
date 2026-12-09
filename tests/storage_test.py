#!/usr/bin/env python3
"""Keeping data (docs/BUILDING.md, "Keeping data"): a domain's keepsakes on a character (SetKeepsake / QueryKeepsake on the player body)
and a domain's own store (/secure/domaindata: Set / Query / Keys), with the `domaindata` command.

Starts the driver on a temporary copy of the mudlib (the demo Town as the world) with three probes, alike but for where they live: one of
the demo world's domain (/domains/town), one of another domain (/domains/other), and one in a level 1 wizard's home (/wiz/wren, sandbox
code). Each probe's verbs act on a named character, so a level 10 wizard can hold the real ones. Checks: a domain writes and reads its
own keys; they survive a relog and a driver restart; another domain can neither read nor write them; sandbox code, and a real probe used
in a workshop, are refused both ways; the limits hold; the admin command works for level 10 and is "What?" to others.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4853 python3 tests/storage_test.py
"""
import os
import re
import shutil
import sys
import tempfile

os.environ.setdefault("LESMUDOS_TEST_PORT", "4853")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check


def probe(cls, ident):
    """A probe item. kset NAME KEY VALUE / kget NAME KEY: keepsakes on that character; dset KEY VALUE / dget KEY / dkeys: the domain's store;
    kfill NAME PREFIX N / dfill N: many keys; klen NAME KEY N / dlen KEY N: a value of N characters."""
    return '''// @inherit /std/item
public class %(cls)s : Item
{
    public override void Create() { Name = "%(ident)s"; Ids.Add("%(ident)s"); ShortDesc = "a %(ident)s"; LongDesc = "A probe."; }
    public override void Init()
    {
        base.Init();
        foreach (var v in new[] { "kset", "kget", "kfill", "klen", "dset", "dget", "dkeys", "dfill", "dlen" }) { var verb = v; AddAction("%(ident)s" + verb, a => Run(verb, a)); }
    }
    private ObjectRef? Who(string name) => Users().FirstOrDefault(u => string.Equals(u.Call<string>("QueryName"), name, StringComparison.OrdinalIgnoreCase));
    private ObjectRef Store => LoadObject("/secure/domaindata");
    private bool Run(string verb, string args)
    {
        var w = args.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        string r;
        try
        {
            switch (verb)
            {
                case "kset": r = "" + (Who(w[0])?.Call<bool>("SetKeepsake", w[1], w.Length > 2 ? w[2] : "")); break;
                case "kget": r = Who(w[0])?.Call<string>("QueryKeepsake", w[1]) ?? "null"; break;
                case "kfill": { var ok = 0; for (var i = 0; i < int.Parse(w[2]); i++) if (Who(w[0])?.Call<bool>("SetKeepsake", w[1] + i, "v") == true) ok++; r = "ok=" + ok; break; }
                case "klen": r = "" + (Who(w[0])?.Call<bool>("SetKeepsake", w[1], new string('x', int.Parse(w[2])))); break;
                case "dset": r = "" + Store.Call<bool>("Set", w[0], w.Length > 1 ? w[1] : ""); break;
                case "dget": r = Store.Call<string>("Query", w[0]) ?? "null"; break;
                case "dkeys": r = string.Join(",", Store.Call<List<string>>("Keys") ?? new List<string>()); r = r == "" ? "none" : r; break;
                case "dfill": { var ok = 0; for (var i = 0; i < int.Parse(w[0]); i++) if (Store.Call<bool>("Set", "f" + i, "v")) ok++; r = "ok=" + ok; break; }
                default: r = "" + Store.Call<bool>("Set", w[0], new string('x', int.Parse(w[1]))); break;
            }
        }
        catch (MudRuntimeException e) { r = "ERR:" + e.Message; }
        Write("PROBE " + verb + " " + r.Replace(" ", "_") + "\\n");
        return true;
    }
}
''' % {"cls": cls, "ident": ident}


def result(text):
    m = re.search(r"PROBE \S+ (\S*)", text)
    return m.group(1) if m else "noprobe:" + text[-200:]


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-storage-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "other"), exist_ok=True)
    os.makedirs(os.path.join(mudlib, "wiz", "wren"), exist_ok=True)
    h.write(mudlib, "/domains/town/storeprobe", probe("TownStoreProbe", "tp"))
    h.write(mudlib, "/domains/other/storeprobe", probe("OtherStoreProbe", "op"))
    h.write(mudlib, "/wiz/wren/storeprobe", probe("WrenStoreProbe", "wp"))
    h.write(mudlib, "/wiz/wren/den", "// @inherit /std/room\npublic class WrenDen : Room { public override void Create() { ShortDesc = \"Wren's Den\"; LongDesc = \"A den.\"; "
            "Exits[\"out\"] = \"/domains/town/square\"; } }\n")
    proc, log = t.start_driver(work, mudlib)
    try:
        chief = h.Client("chief")
        chief.read_until("> ")
        check("chief becomes level 10", chief.command("promote " + h.SECRET), "level 10 wizard")
        pat = h.Client("pat")
        pat.read_until("> ")
        wren = h.Client("wren")
        wren.read_until("> ")
        chief.command("promote wren 1")
        t.quiet(wren, 1.0)
        for p in ("/domains/town/storeprobe", "/domains/other/storeprobe"):
            check("setup: chief clones " + p, chief.command("clone " + p), "Cloned")

        def c(line, who=None):
            return result((who or chief).command(line))  # chief: the current client (a new one after the restart)

        # ================================================================ keepsakes: the owner
        check("keep: the town writes town.score on pat", c("tpkset pat town.score 42"), "True")
        check("keep: and reads it", c("tpkget pat town.score"), "42")
        check("keep: a key of another domain is refused to the town", c("tpkset pat other.score 1"), "False")
        check("keep: a key without a domain is refused", c("tpkset pat score 1"), "False")
        check("keep: a key with capitals is refused", c("tpkset pat town.Score 1"), "False")
        # ================================================================ keepsakes: another domain
        check("keep: another domain cannot read the town's key", c("opkget pat town.score"), "null")
        check("keep: nor write it", c("opkset pat town.score 99"), "False")
        check("keep: it has its own", (c("opkset pat other.score 5"), c("opkget pat other.score"))[1], "5")
        check("keep: the town's is unchanged", c("tpkget pat town.score"), "42")
        # ================================================================ keepsakes: limits
        check("limit: a value of 256 characters is kept", c("tpklen pat town.long 256"), "True")
        check("limit: a value of 257 is refused", c("tpklen pat town.long 257"), "False")
        check("limit: and the 256 stays", c("tpkget pat town.long"), "x" * 256)
        check("limit: a key of 65 characters is refused", c("tpkset pat town." + "k" * 60 + " 1"), "False")
        check("limit: 16 keys per domain (2 kept, 14 more fit of 20)", c("tpkfill pat town.f 20"), "ok=14")
        check("limit: the other domain still has room", c("opkset pat other.two 2"), "True")
        check("limit: an empty value removes a key", (c("tpkset pat town.long"), c("tpkget pat town.long"))[1], "null")
        check("limit: and frees its place", c("tpkset pat town.new 1"), "True")
        check("limit: but no more", c("tpkset pat town.newer 1"), "False")
        # ================================================================ keepsakes: survive a relog
        pat.command("quit", marker="Goodbye")
        pat = h.Client("pat")
        pat.read_until("> ")
        check("persist: the keepsake survives a relog", c("tpkget pat town.score"), "42")
        check("hidden: score shows nothing of it", pat.command("score"), absent=("town.score",))

        # ================================================================ domain data: the owner and another domain
        check("data: the town keeps a score list", c("tpdset best Pat:42,Ada:17"), "True")
        check("data: and reads it", c("tpdget best"), "Pat:42,Ada:17")
        check("data: its keys", c("tpdkeys"), "best")
        check("data: another domain cannot read it", c("opdget best"), "null")
        check("data: nor see its keys", c("opdkeys"), "none")
        check("data: another domain writing the same key writes its own", (c("opdset best Zed:1"), c("tpdget best"))[1], "Pat:42,Ada:17")
        check("data: a value of 4000 is kept", c("tpdlen big 4000"), "True")
        check("data: a value of 4001 is refused", c("tpdlen big2 4001"), "False")
        check("data: a key of 49 characters is refused", c("tpdset " + "k" * 49 + " 1"), "False")
        check("data: 32 keys per domain (2 kept, 30 more fit of 40)", c("tpdfill 40"), "ok=30")
        check("data: an empty value removes a key", (c("tpdset big"), c("tpdget big"))[1], "null")

        # ================================================================ sandbox space: refused both ways
        wren.command("goto ~/den")
        check("sandbox: wren is in her workshop", wren.command("score"), "[in the workshop")
        check("sandbox: wren clones her probe", wren.command("clone ~/storeprobe"), "Cloned")
        check("sandbox: her code cannot write a player's keepsake", c("wpkset pat town.score 1", wren), "False")
        check("sandbox: nor read it", c("wpkget pat town.score", wren), "null")
        check("sandbox: nor her own", c("wpkset wren town.x 1", wren), "False")
        check("sandbox: her code cannot write domain data", c("wpdset best 1", wren), "False")
        check("sandbox: nor read it", c("wpdget best", wren), "null")
        check("sandbox: nor list keys", c("wpdkeys", wren), "none")
        wren.command("out")
        chief.command("goto /domains/town/square")
        chief.command("clone /domains/town/storeprobe")
        chief.command("give tp to wren")
        wren.command("goto ~/den")
        check("workshop: a real town probe used in the workshop cannot write a keepsake on pat", c("tpkset pat town.score 7", wren), "False")
        check("workshop: nor on wren", c("tpkset wren town.x 1", wren), "False")
        check("workshop: nor read", c("tpkget pat town.score", wren), "null")
        check("workshop: nor write domain data", c("tpdset best 1", wren), "False")
        check("workshop: nor read it", c("tpdget best", wren), "null")
        wren.command("out")
        check("sandbox: pat's keepsake is unchanged", c("tpkget pat town.score"), "42")
        check("sandbox: the town's data is unchanged", c("tpdget best"), "Pat:42,Ada:17")
        check("outside: the real probe works again for wren", c("tpkset wren town.x 1", wren), "True")

        # ================================================================ the admin command
        check("admin: level 10 lists the domains", chief.command("domaindata"), "town (", "other (")
        check("admin: and one domain's keys", chief.command("domaindata town"), "best = Pat:42,Ada:17")
        check("admin: a player gets What?", pat.command("domaindata"), "What?", absent=("town",))
        check("admin: a level 1 wizard gets What?", wren.command("domaindata town"), "What?", absent=("Pat:42",))
        check("admin: clear one key", chief.command("domaindata other clear best"), "Removed 1 key(s)")
        check("admin: it is gone", c("opdget best"), "null")

        # ================================================================ a driver restart
        for x in (pat, wren, chief):
            x.command("quit", marker="Goodbye")
        proc.terminate()
        proc.wait(timeout=30)
        log.close()
        proc, log = t.start_driver(work, mudlib)
        chief = h.Client("chief")
        chief.read_until("> ")
        pat = h.Client("pat")
        pat.read_until("> ")
        chief.command("clone /domains/town/storeprobe")
        check("restart: the domain data survives", c("tpdget best"), "Pat:42,Ada:17")
        check("restart: the keepsake survives", c("tpkget pat town.score"), "42")
        check("restart: clear all of a domain", chief.command("domaindata town clear all"), "Removed")
        check("restart: nothing left of it", c("tpdkeys"), "none")
        for x in (pat, chief):
            x.command("quit", marker="Goodbye", timeout=5)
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
    print("\nAll storage checks passed.")


if __name__ == "__main__":
    main()
