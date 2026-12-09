#!/usr/bin/env python3
"""The wizard's workroom and the `home` command (docs/BUILDING.md, "Your workroom").

Starts the driver against a temporary copy of the mudlib (the demo Town as the world) with a little real test content under
/domains/hometest (an arena with a harmless creature, a relic), and checks: a new wizard gets a workroom made from the template;
a wizard without one gets it at login and on `home`; `home` takes the wizard there through the workshop's own entrance, and the room
shows the sample text and the note; an edit, reloaded, shows and is never written over; a deleted workroom comes back fresh; a
workroom that does not compile leaves the wizard where he is; `home` is refused in a fight; a player gets "What?"; the way out works and
the workshop's rules hold for a wizard who came by `home`; and `home` writes nowhere but the wizard's own home, whoever asks.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4851 python3 tests/home_test.py
"""
import os
import re
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4851")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check
SECRET = h.SECRET
TOWN = "Town Square"

ARENA = '''// @inherit /std/room
public class HomeTestArena : Room
{
    public override void Create()
    {
        ShortDesc = "Home Test Arena";
        LongDesc = "A sanded floor for the home test.";
        Exits["out"] = "/domains/town/square";
        AddSpawn("/domains/hometest/dummy");
    }
}
'''

DUMMY = '''// @inherit /std/monster
public class HomeTestDummy : Monster
{
    public override void Create()
    {
        Name = "dummy"; Ids.Add("dummy"); ShortDesc = "a sparring dummy";
        LongDesc = "A padded dummy that hits back, very gently.";
        Level = 1; MaxVitality = 5000; DamageMin = 1; DamageMax = 1; ToHit = -50; XpValue = 1; Aggressive = false;
    }
}
'''

RELIC = '''// @inherit /std/item
public class HomeTestRelic : Item
{
    public override void Create() { Name = "relic"; Ids.Add("relic"); ShortDesc = "a home test relic"; LongDesc = "A relic."; Value = 10; }
}
'''

# A wizard's own object that tries to make the template be written on someone's behalf, and to take over the `home` verb.
POKER = '''// @inherit /std/item
public class AdaPoker : Item
{
    public override void Create() { Name = "poker"; Ids.Add("poker"); ShortDesc = "a poker"; LongDesc = "It pokes."; }
    public override void Init() { base.Init(); AddAction("poke", Poke); AddAction("home", Fake); }
    private bool Fake(string args) { Write("FAKE HOME\\n"); return true; }
    private bool Poke(string args)
    {
        var name = args.Trim();
        var target = Users().FirstOrDefault(u => u.Call<string>("QueryName") == name);
        if (target == null) { Write("POKE none\\n"); return true; }
        string Try(Func<object?> f) { try { var r = f(); return r == null ? "null" : r.ToString() ?? "null"; } catch (MudRuntimeException) { return "ERR"; } }
        var a = Try(() => { target.Call("PrepareHome"); return "called"; });
        var b = Try(() => target.Call<object>("EnsureWorkroom"));
        var c = Try(() => { WriteFile("/wiz/" + name.ToLowerInvariant() + "/workroom.cs", "// nothing"); return "wrote"; });
        var d = Try(() => { MakeDir("/wiz/" + name.ToLowerInvariant() + "/x"); return "made"; });
        Write($"POKE prepare={a} ensure={b} write={c} mkdir={d}\\n");
        return true;
    }
}
'''


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-home-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    h.set_world(mudlib, WorkroomTemplate="/std/workroom_template.txt")  # the engine's own template, also in a game's tree
    os.makedirs(os.path.join(mudlib, "domains", "hometest"), exist_ok=True)
    for name, src in (("arena", ARENA), ("dummy", DUMMY), ("relic", RELIC)):
        h.write(mudlib, "/domains/hometest/" + name, src)
    proc, log = t.start_driver(work, mudlib)

    def workroom(name):
        return os.path.join(mudlib, "wiz", name, "workroom.cs")

    def read(name):
        with open(workroom(name)) as f:
            return f.read()

    def workrooms():
        """Every workroom.cs anywhere under /wiz, as paths relative to the mudlib."""
        found = set()
        for top, _dirs, files in os.walk(os.path.join(mudlib, "wiz")):
            for f in files:
                if f == "workroom.cs":
                    found.add(os.path.relpath(os.path.join(top, f), mudlib))
        return found

    try:
        chief = h.Client("chief")
        chief.read_until("> ")
        got = chief.command("promote " + SECRET)
        check("chief becomes level 10, and the bootstrap makes a workroom", got, "level 10 wizard", "A workroom has been made for you")
        check("chief's workroom file exists", "yes" if os.path.isfile(workroom("chief")) else "no", "yes")

        pat = h.Client("pat")
        pat.read_until("> ")
        ada = h.Client("ada")
        ada.read_until("> ")
        bea = h.Client("bea")
        bea.read_until("> ")
        cal = h.Client("cal")
        cal.read_until("> ")

        # ================================================================ made when a character is made a wizard
        check("a player has no workroom", "no" if not os.path.exists(workroom("pat")) else "yes", "no")
        chief.command("promote ada 1")
        got = ada.read_until("help home", timeout=10)
        check("promotion: the new wizard is told of the workroom", got, "A workroom has been made for you", "~/workroom.cs", "home")
        source = read("ada")
        check("promotion: the file is the template with the wizard's name", source,
              "// @inherit /std/room", "public class AdaWorkroom : Room", 'ShortDesc = "Ada\'s Workroom";', 'SetCredits("Ada");',
              "/wiz/ada/workroom.cs", 'Exits["out"] = "/domains/town/square";', absent=("$NAME$", "$HOME$", "$OUT$"))
        check("the template is commented as a lesson", source, "// Details: things to look at.", "docs/BUILDING.md", "// A readable:")

        # ================================================================ a wizard who has none: at login, and on home
        chief.command("promote bea 1")
        bea.read_until("help home", timeout=10)
        os.remove(workroom("bea"))  # as a wizard made before workrooms existed
        bea.command("quit", marker="Goodbye")
        bea = h.Client("bea")
        got = bea.read_until("> ")
        check("login: a wizard without a workroom gets one", got, "A workroom has been made for you")
        check("login: the file is there again", "yes" if os.path.isfile(workroom("bea")) else "no", "yes")
        os.remove(workroom("bea"))
        bea.command("look")

        # ================================================================ home: the way in
        got = ada.command("home")
        check("home: the wizard steps into the workshop and sees the room", got,
              "You step into the workshop. Nothing that happens here will follow you out.", "Ada's Workroom",
              "A quiet, square room with plain white walls", "a note is pinned to the wall")
        seen = bea.read_until("goes home in a puff of smoke", timeout=10)
        check("home: onlookers see the wizard go", seen, "Ada goes home in a puff of smoke.")
        check("home: the room's note", ada.command("read note"),
              "This is your workroom, Ada", "/wiz/ada/workroom.cs", "edit ~/workroom", "update ~/workroom", "home", "out",
              "docs/BUILDING.md")
        check("home: a detail", ada.command("look at model"), "A house of card and glue")
        check("home: the note as seen", ada.command("look at note"), "A note pinned beside the door")
        check("home: credits name the wizard", ada.command("credit"), "Ada")
        check("home: the workshop marker", ada.command("score"), "[in the workshop: nothing here is saved]")
        check("home twice: already there", ada.command("home"), "You are already in your workroom.", absent=("puff of smoke",))
        check("home NAME does not exist", ada.command("home bea"), "Usage: home", absent=("Workroom",))
        check("home NAME wrote nothing for bea", "no" if not os.path.exists(workroom("bea")) else "yes", "no")

        got = bea.command("home")
        check("home: a wizard without a workroom gets one on home", got, "A workroom has been made for you", "Bea's Workroom",
              "You step into the workshop")

        # ================================================================ the way out
        got = ada.command("out")
        check("out: the template's exit leads out of the workshop", got, "You leave the workshop as you entered it.", TOWN)

        # ================================================================ the workshop's rules hold for a wizard who came by home
        chief.command("goto /domains/town/square")
        chief.command("clone /domains/hometest/relic")
        check("setup: chief gives ada a real relic", chief.command("give relic to ada"), "relic")
        check("setup: ada carries it", ada.command("i"), "a home test relic")
        ada.command("home")
        check("rule: real things cannot be set down in the workshop", ada.command("drop relic"),
              "Real things cannot be set down in the workshop")
        check("rule: a clone made in the workroom is a sandbox object", ada.command("clone /domains/hometest/relic"), "Cloned")
        check("rule: two relics carried", ada.command("i"), "home test relic")
        got = ada.command("out")
        check("rule: leaving restores the wizard", got, "You leave the workshop as you entered it.")
        inv = ada.command("i")
        count = len(re.findall(r"home test relic", inv))
        check("rule: the workroom's clone did not come out, the real relic did", inv + f" count={count}", "count=1",
              absent=("2 home test relic", "two home test relic"))

        # ================================================================ edit, reload, never overwritten
        ada.command("home")
        lines = read("ada").split("\n")
        n = next(i for i, line in enumerate(lines, 1) if "ShortDesc = " in line)
        check("edit: the editor opens the workroom", ada.ed("edit ~/workroom"), "Editing /wiz/ada/workroom.cs")
        ada.command(f"c {n}", marker="only .")
        ada.send('        ShortDesc = "Ada\'s Den of Plans";')
        ada.ed(".")
        check("edit: saved", ada.command("x"), "Wrote /wiz/ada/workroom.cs")
        got = ada.command("update ~/workroom")
        check("reload: update in the workroom replaces it", got, "Recompiled /wiz/ada/workroom", "Replaced /wiz/ada/workroom")
        check("reload: the change shows", ada.command("look"), "Ada's Den of Plans")
        check("reload: still in the workshop", ada.command("score"), "[in the workshop: nothing here is saved]")
        ada.command("out")
        got = ada.command("home")
        check("not overwritten: home after an edit shows the edit", got, "Ada's Den of Plans", absent=("A workroom has been made",))
        check("not overwritten: the file keeps the edit", read("ada"), "Ada's Den of Plans")
        chief.command("promote ada 1")  # promoting again (the same level) is refused or harmless: the file stays
        ada.command("quit", marker="Goodbye")
        ada = h.Client("ada")
        ada.read_until("> ")
        check("not overwritten: a login keeps the edit", read("ada"), "Ada's Den of Plans")

        # ================================================================ deleted: home makes a fresh one
        ada.command("delete ~/workroom", marker="(y/n)")
        check("delete: the workroom file is deleted", ada.command("y"), "Deleted")
        got = ada.command("home")
        check("delete: home makes a fresh workroom and shows it", got, "A workroom has been made for you", "Ada's Workroom",
              absent=("Den of Plans",))
        check("delete: the fresh file is the template", read("ada"), 'ShortDesc = "Ada\'s Workroom";')
        ada.command("out")

        # ================================================================ a workroom that does not compile
        # Cal is a new wizard whose workroom has never been loaded: his own edit breaks it before he first goes home.
        bea.command("out")
        chief.command("promote cal 1")
        cal.read_until("help home", timeout=10)
        h.edit(mudlib, "/wiz/cal/workroom", 'ShortDesc = "Cal\'s Workroom";', 'ShortDesc = "Cal\'s Workroom" oops;')
        cal.command("goto /domains/hometest/arena")
        got = cal.command("home")
        check("broken: home says the workroom does not compile and shows the error", got,
              "Your workroom does not compile, so you stay where you are", "Failed to compile /wiz/cal/workroom", "workroom.cs(",
              absent=("You step into the workshop",))
        check("broken: the wizard is where he was", cal.command("look"), "Home Test Arena")
        check("broken: and not in the workshop", cal.command("score"), absent=("[in the workshop",))
        check("broken: the file is left as he wrote it", read("cal"), "oops")
        h.edit(mudlib, "/wiz/cal/workroom", '" oops;', '";')
        check("broken: fixed, home works", cal.command("home"), "Cal's Workroom", "You step into the workshop")
        cal.command("out")
        # An edit that does not compile while the room is loaded: update says so and the loaded room stays; home is not stranded.
        h.edit(mudlib, "/wiz/bea/workroom", 'Safe = true;', 'Safe = true oops;')
        check("broken while loaded: update shows the error", bea.command("update ~/workroom"), "Failed to compile")
        bea.command("out")
        check("broken while loaded: home goes to the room still loaded", bea.command("home"), "Bea's Workroom")
        h.edit(mudlib, "/wiz/bea/workroom", 'Safe = true oops;', 'Safe = true;')
        bea.command("out")

        # ================================================================ not in a fight
        ada.command("goto /domains/hometest/arena")
        ada.command("kill dummy")
        got = ada.command("home")
        check("fight: home is refused in a fight", got, "You cannot go home in the middle of a fight.", absent=("Workroom",))
        check("fight: still in the arena", ada.command("look"), "Home Test Arena")
        chief.command("goto /domains/hometest/arena")
        chief.command("slay dummy")
        t.quiet(ada, 1.0)

        # ================================================================ not for players
        check("player: home is an unknown command", pat.command("home"), "What?", absent=("workroom", "Workroom"))
        check("player: help home says nothing of it", pat.command("help home"), absent=("workroom", "Workroom"))
        check("wizard: help home", ada.command("help home"), "your workroom, /wiz/ada/workroom.cs", "edit ~/workroom", "update ~/workroom")
        check("wizard: the command list names home", ada.command("help"), "home", "go to your own workroom")
        check("player: no workroom was made for the player", "no" if not os.path.exists(workroom("pat")) else "yes", "no")

        # ================================================================ home writes only the wizard's own workroom
        before = workrooms()
        os.remove(workroom("bea"))
        ada.command("home")
        h.write(mudlib, "/wiz/ada/poker", POKER)
        check("sandbox: ada clones her poker in the workroom", ada.command("clone ~/poker"), "Cloned")
        os.remove(workroom("ada"))
        got = ada.command("poke Bea")
        check("sandbox: her code cannot make bea's workroom be written, nor write it itself", got,
              "POKE prepare=", "write=ERR", "mkdir=ERR", absent=("write=wrote", "mkdir=made"))
        got = ada.command("poke Ada")
        check("sandbox: nor her own", got, "POKE prepare=", "write=ERR", "mkdir=ERR", absent=("write=wrote", "mkdir=made"))
        check("sandbox: no file for bea", "no" if not os.path.exists(workroom("bea")) else "yes", "no")
        check("sandbox: no file for ada", "no" if not os.path.exists(workroom("ada")) else "yes", "no")
        check("sandbox: the workroom cannot take over home", ada.command("home"), absent=("FAKE HOME",))
        check("sandbox: home from inside the workshop still makes only her own", read("ada") if os.path.exists(workroom("ada")) else "missing",
              "public class AdaWorkroom")
        ada.command("out")
        check("only own: the set of workrooms is the wizards' own", " ".join(sorted(workrooms())),
              "wiz/ada/workroom.cs", "wiz/chief/workroom.cs", "wiz/cal/workroom.cs", absent=("wiz/bea/", "wiz/pat/"))
        check("only own: nothing new beside them", "ok" if workrooms() <= before | {"wiz/ada/workroom.cs"} else str(workrooms()), "ok")

        # Names: the login takes letters only (no dot, slash or space), so no character's name can name another path.
        for odd in ("../bea", "bea/x", "a.b", "bea x"):
            c = h.Client(odd, login=False)
            got = c.read_any(("Another name?", "Password", "characters): "), timeout=10)
            check(f"name: the login refuses {odd!r}", got, "Names are 2 to 16 letters", absent=("characters): ",))
            c.sock.close()
        # A name of letters outside a to z (the login accepts any letter): it gets a home, but no workroom is made for it.
        c = h.Client("Ålf", login=False)
        got = c.read_any(("Another name?", "Try again", "Password", "characters): ", "> "), timeout=10)
        c.sock.close()
        if "characters): " in got:
            alf = h.Client("Ålf")
            alf.read_until("> ")
            chief.command("promote Ålf 1")
            t.quiet(alf, 1.0)
            got = alf.command("home")
            check("name: a name outside a to z gets no workroom, and says so", got, "A workroom is made only for a name of the plain letters a to z",
                  absent=("You step into the workshop",))
            check("name: nothing was written for it", " ".join(sorted(workrooms())), absent=("lf/",))
            alf.command("quit", marker="Goodbye")
        else:
            # Today the save store refuses such a name before a character exists (the login shows its error): nothing to promote.
            check("name: no character can be made with a name outside a to z", got, absent=("characters): ", "Password"))
            check("name: and no home or workroom exists for one", " ".join(sorted(workrooms())), absent=("lf/",))

        for c in (chief, pat, ada, bea, cal):
            try:
                c.command("quit", marker="Goodbye", timeout=5)
            except Exception:
                pass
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
    print("\nAll home checks passed.")


if __name__ == "__main__":
    main()
