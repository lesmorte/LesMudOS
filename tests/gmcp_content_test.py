#!/usr/bin/env python3
"""Content's own GMCP packages (docs/BUILDING.md, "Sending data to a client"): /secure/gmcp Content(player, name, data).

Starts the driver on a temporary copy of the mudlib (the demo Town as the world) with a card table of the demo world's domain
(/domains/town/cardtable) and the same table in a level 1 wizard's home (/wiz/wren/cards/table, sandbox code). Checks: the table sends
Game.Town.<name> to a player in its room and the client gets well-formed data; a name that would be an engine package (Char.Vitals) or
anything but letters is refused; a player in another room gets nothing; a client without GMCP, or one that did not ask for Game, gets
nothing; the size, depth and per-second limits; the sandbox: the wizard's table reaches the wizard in her own workshop as
Game.Cards.<name>, and neither a player outside nor a visiting wizard.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4855 python3 tests/gmcp_content_test.py
"""
import os
import re
import shutil
import sys
import tempfile

os.environ.setdefault("LESMUDOS_TEST_PORT", "4855")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check
SUPPORTS = ("Char 1", "Room 1", "Comm.Channel 1", "Game 1")


def table(cls):
    """deal NAME: a hand and the table to that player; dealas NAME PACKAGE: the same under another name; dealbig NAME N: a string of N
    characters; dealdeep NAME N: lists N deep; dealburst NAME N: N sends at once, prints how many went."""
    return '''// @inherit /std/item
public class %(cls)s : Item
{
    public override void Create() { Name = "table"; Ids.Add("table"); ShortDesc = "a card table"; LongDesc = "A green baize card table."; }
    public override void Init()
    {
        base.Init();
        foreach (var v in new[] { "deal", "dealas", "dealbig", "dealdeep", "dealburst" }) { var verb = v; AddAction(verb, a => Run(verb, a)); }
    }
    private ObjectRef? Who(string name) => Users().FirstOrDefault(u => string.Equals(u.Call<string>("QueryName"), name, StringComparison.OrdinalIgnoreCase));
    private bool Send(ObjectRef? to, string name, object? data) => to != null && LoadObject("/secure/gmcp").Call<bool>("Content", to, name, data);
    private bool Run(string verb, string args)
    {
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var to = w.Length > 0 ? Who(w[0]) : null;
        var hand = new Dictionary<string, object?>
        {
            ["cards"] = new List<object?> { "7h", "Qs", "Ad" },
            ["table"] = new Dictionary<string, object?> { ["pot"] = 12, ["turn"] = "Pat", ["open"] = true, ["note"] = "say \\"hi\\"\\n" },
        };
        string r;
        switch (verb)
        {
            case "deal": r = "" + Send(to, "Hand", hand); break;
            case "dealas": r = "" + Send(to, w[1], hand); break;
            case "dealbig": r = "" + Send(to, "Big", new string('x', int.Parse(w[1]))); break;
            case "dealdeep":
            {
                object? v = 1;
                for (var i = 0; i < int.Parse(w[1]); i++) v = new List<object?> { v };
                r = "" + Send(to, "Deep", v);
                break;
            }
            default:
            {
                var n = 0;
                for (var i = 0; i < int.Parse(w[1]); i++) if (Send(to, "Burst", i)) n++;
                r = "sent=" + n;
                break;
            }
        }
        Write("DEAL " + verb + " " + r + "\\n");
        return true;
    }
}
''' % {"cls": cls}


def result(text):
    m = re.search(r"DEAL \S+ (\S+)", text)
    return m.group(1) if m else "nodeal:" + text[-200:]


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-gmcpcontent-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    h.write(mudlib, "/domains/town/cardtable", table("TownCardTable"))
    os.makedirs(os.path.join(mudlib, "wiz", "wren", "cards"), exist_ok=True)
    h.write(mudlib, "/wiz/wren/cards/table", table("WrenCardTable"))
    h.write(mudlib, "/wiz/wren/cards/den", "// @inherit /std/room\npublic class WrenCardDen : Room { public override void Create() { ShortDesc = \"Wren's Card Den\"; "
            "LongDesc = \"A den.\"; Exits[\"out\"] = \"/domains/town/square\"; } }\n")
    proc, log = t.start_driver(work, mudlib)
    try:
        chief = t.GClient("chief", supports=SUPPORTS)
        chief.read_until("> ")
        check("chief becomes level 10", chief.command("promote " + h.SECRET), "level 10 wizard")
        pat = t.GClient("pat", supports=SUPPORTS)
        pat.read_until("> ")
        ann = t.GClient("ann", supports=SUPPORTS)
        ann.read_until("> ")
        plain = t.GClient("plain", answer="dont")
        plain.read_until("> ")
        picky = t.GClient("picky", supports=("Char 1", "Room 1"))
        picky.read_until("> ")
        wren = t.GClient("wren", supports=SUPPORTS)
        wren.read_until("> ")
        chief.command("promote wren 1")
        t.quiet(wren, 1.0)
        ann.command("north")  # Ann waits in the tavern, another room
        check("setup: chief clones the town's card table", chief.command("clone /domains/town/cardtable"), "Cloned")

        def deal(line, who=None):
            return result((who or chief).command(line))

        # ================================================================ a player in the room
        since = pat.mark()
        check("send: the table deals to Pat in its room", deal("deal pat"), "True")
        got = pat.wait("Game.Town.Hand", since=since)
        check("send: Pat's client gets Game.Town.Hand, well formed", repr(got),
              "'cards': ['7h', 'Qs', 'Ad']", "'pot': 12", "'turn': 'Pat'", "'open': True", "'note': 'say \"hi\"\\n'")
        check("send: as the only new frame of the Game namespace", " ".join(p for p, _ in pat.frames[since:] if p.startswith("Game")), "Game.Town.Hand")
        # ================================================================ names
        since = pat.mark()
        for bad in ("Char.Vitals", "Room.Info", "Vitals2", "Hand_x"):
            check(f"name: {bad} is refused", deal(f"dealas pat {bad}"), "False")
        pat.pump(0.8)
        check("name: nothing of the engine's packages or other names arrived", " ".join(p for p, _ in pat.frames[since:]),
              absent=("Char.Vitals", "Game.Town.Char", "Vitals2", "Hand_x"))
        # ================================================================ who may receive
        since = ann.mark()
        check("room: a player in another room is refused", deal("deal ann"), "False")
        check("room: and receives nothing", "quiet" if ann.quiet("Game.Town.Hand", since) else "got", "quiet")
        check("client: a client without GMCP is refused", deal("deal plain"), "False")
        since = picky.mark()
        check("client: a client that did not ask for Game gets nothing", deal("deal picky"), "False")
        check("client: and receives nothing", "quiet" if picky.quiet("Game.Town.Hand", since) else "got", "quiet")
        # ================================================================ limits
        since = pat.mark()
        check("limit: a string of 8,000 characters goes", deal("dealbig pat 8000"), "True")
        check("limit: and arrives whole", str(len((pat.wait("Game.Town.Big", since=since) or ""))), "8000")
        check("limit: one of 8,200 is refused", deal("dealbig pat 8200"), "False")
        check("limit: lists 5 deep go", deal("dealdeep pat 5"), "True")
        check("limit: 7 deep are refused", deal("dealdeep pat 7"), "False")
        t.quiet(pat, 1.2)
        check("limit: at most 10 a second to one player; the rest dropped", deal("dealburst pat 25"), "sent=10")
        t.quiet(pat, 1.2)
        check("limit: the next second has room again", deal("deal pat"), "True")

        # ================================================================ sandbox space
        wren.command("goto ~/cards/den")
        check("sandbox: wren is in her workshop", wren.command("score"), "[in the workshop")
        check("sandbox: wren clones her table there", wren.command("clone ~/cards/table"), "Cloned")
        since = wren.mark()
        check("sandbox: her table deals to her", deal("deal wren", wren), "True")
        check("sandbox: as Game.Cards.Hand, the directory's name", repr(wren.wait("Game.Cards.Hand", since=since)), "'cards': ['7h', 'Qs', 'Ad']")
        since = pat.mark()
        check("sandbox: not to a player outside", deal("deal pat", wren), "False")
        check("sandbox: who receives nothing", "quiet" if pat.quiet("Game.Cards.Hand", since) else "got", "quiet")
        chief.command("goto /wiz/wren/cards/den")
        since = chief.mark()
        check("sandbox: not to a wizard visiting her workshop", deal("deal chief", wren), "False")
        check("sandbox: who receives nothing", "quiet" if chief.quiet("Game.Cards.Hand", since) else "got", "quiet")
        chief.command("out")
        wren.command("out")
        check("sandbox: her table did not come out", wren.command("i"), absent=("card table",))

        for c in (chief, pat, ann, plain, picky, wren):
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
    print("\nAll GMCP content checks passed.")


if __name__ == "__main__":
    main()
