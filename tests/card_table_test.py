#!/usr/bin/env python3
"""The shared table machinery, /std/card_table (docs/BUILDING.md, "A card table").

Starts the driver on a temporary copy of the mudlib (the demo Town as the world) with a fixture game of its own under /domains/cardtest: High Card
(each seated player in turn takes one card; the highest wins), a second, empty table for the shared verbs, and a probe for the level 10 wizard.
Checks: the test hook answers only a level 10 wizard; seats, the seat limit, the waiting list and SeatWaiting; unjoin refused in a hand; onlookers;
the turn clock (a slow player passes); taking out someone gone for the grace time (the game's TakenOut moves the turn on); the client data: the table
to the seated, the waiting and the onlookers, the hand only to its own player, nothing to a client without Game, the over and gone packages, a
rising seq, and the rate in a burst; the keepsake and store helpers (written under the game's own domain); two tables in one room and the shared verbs.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4860 python3 tests/card_table_test.py
"""
import os
import re
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4860")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check
SUPPORTS = ("Char 1", "Room 1", "Comm.Channel 1", "Game 1")
D = "/domains/cardtest/"
PKG = "Game.Cardtest."

HIGHCARD = r"""// @inherit /std/card_table
/// <summary>A fixture game for the card table's suite: each seated player in turn takes one card; the highest wins.</summary>
public class CardtestHighCard : CardTable
{
    private readonly Dictionary<string, int> held = new();
    private readonly List<string> order = new();
    private int at = -1;
    private List<int> deck = new();
    private List<int>? fixedDeck;
    private bool on;

    public override void Create()
    {
        base.Create();
        Name = "high card table"; Ids.Add("highcard"); Ids.Add("high card");
        GameName = "High Card"; MaxSeats = 3; TableWords = new[] { "highcard", "high card" };
    }

    public override string? Short() => on ? "a High Card table (a hand is on)" : "a High Card table";
    public override string Long() => "A table for High Card.\n";
    protected override bool HandInPlay() => on;

    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        AddAction("deal", CmdDeal);
        AddAction("pick", CmdTake);
    }

    private string Turn() => on && at >= 0 && at < order.Count ? order[at] : "";

    private bool CmdDeal(string a)
    {
        if (on) { NotifyFail("A hand is on."); return false; }
        SeatWaiting();
        if (Seated.Count == 0) { NotifyFail("No one is seated."); return false; }
        deck = fixedDeck ?? Enumerable.Range(1, 20).ToList();
        if (fixedDeck == null) Shuffle(deck);
        fixedDeck = null;
        order.Clear(); order.AddRange(Seated); held.Clear(); on = true; at = 0;
        TellAll("The cards are cut.  It is " + Nm(Turn()) + "'s move.\n");
        StartClock(20);
        Changed();
        return true;
    }

    private bool CmdTake(string a)
    {
        var key = KeyOf(ThisPlayer()!);
        if (!on || !order.Contains(key)) { NotifyFail("You are not in this hand."); return false; }
        if (key != Turn()) { NotifyFail("It is not your move."); return false; }
        var card = deck[0];
        deck.RemoveAt(0);
        held[key] = card;
        TellAll(Nm(key) + " takes a " + card + ".\n");
        Advance();
        return true;
    }

    private void Advance()
    {
        at++;
        if (at >= order.Count) { End(); return; }
        TellAll("It is " + Nm(Turn()) + "'s move.\n");
        StartClock(20);
        Changed();
    }

    protected override void ClockRanOut()
    {
        if (!on) return;
        TellAll(Nm(Turn()) + " is too slow, and passes.\n");
        Advance();
    }

    protected override void TakenOut(string key)
    {
        var idx = order.IndexOf(key);
        if (idx < 0) return;
        var wasTurn = idx == at;
        order.RemoveAt(idx);
        held.Remove(key);
        if (idx < at) at--;
        if (order.Count == 0)
        {
            on = false;
            StopClock();
            Over(new Dictionary<string, object?> { ["reason"] = "abandoned" }, "No one is left.");
            return;
        }
        if (wasTurn) { at--; Advance(); }
        Changed();
    }

    private void End()
    {
        on = false;
        StopClock();
        var best = order.OrderByDescending(k => held.GetValueOrDefault(k)).ThenBy(k => order.IndexOf(k)).First();
        foreach (var k in order)
        {
            var body = Body(k);
            if (body == null) continue;
            var t = ReadInts(body, "cardtest.score", 2);
            t[0]++;
            if (k == best) t[1]++;
            WriteInts(body, "cardtest.score", t);
        }
        var list = ReadStore("winners");
        WriteStore("winners", list == "" ? best : list + "," + best);
        TellAll(Nm(best) + " wins with " + held.GetValueOrDefault(best) + ".\n");
        Over(new Dictionary<string, object?> { ["reason"] = "win", ["winner"] = best }, Nm(best) + " wins.");
    }

    protected override Dictionary<string, object?> BuildTable(string forKey, string seat)
    {
        var seats = new List<object?>();
        foreach (var k in Seated)
            seats.Add(new Dictionary<string, object?> { ["id"] = k, ["name"] = Nm(k), ["held"] = held.GetValueOrDefault(k), ["turn"] = k == Turn() });
        var waiting = new List<object?>();
        foreach (var k in Waiting) waiting.Add(new Dictionary<string, object?> { ["id"] = k, ["name"] = Nm(k) });
        return new Dictionary<string, object?> { ["on"] = on, ["players"] = seats, ["waiting"] = waiting, ["turn"] = Turn(), ["clock"] = ClockLeft() };
    }

    protected override Dictionary<string, object?>? BuildHand(string key)
        => new() { ["card"] = held.GetValueOrDefault(key), ["turn"] = key == Turn() };

    protected override string GameHook(string what, string arg)
    {
        switch (what)
        {
            case "deck": fixedDeck = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList(); return "ok";
            case "state": return (on ? "on" : "off") + " turn=" + Turn() + " order=" + string.Join(",", order);
        }
        return "unknown";
    }

    protected override void GameReset() { on = false; order.Clear(); held.Clear(); fixedDeck = null; at = -1; }
}
"""

OTHER = r"""// @inherit /std/card_table
/// <summary>A second table with no game of its own: two tables in one room share the verbs join, unjoin, watch and unwatch.</summary>
public class CardtestOther : CardTable
{
    public override void Create()
    {
        base.Create();
        Name = "other table"; Ids.Add("other");
        GameName = "Other"; MaxSeats = 2; TableWords = new[] { "other" };
    }
    public override string? Short() => "an Other table";
    protected override Dictionary<string, object?> BuildTable(string forKey, string seat) => new() { ["on"] = false };
}
"""


NAIVE = r"""// @inherit /std/thing
/// <summary>An older kind of table that knows nothing of shared verbs: its join takes any words. It answers to "game", so the card tables leave it the bare word.</summary>
public class CardtestNaive : Thing
{
    public override void Create() { Name = "naive game"; Ids.Add("game"); Ids.Add("naive"); }
    public override string? Short() => "a naive game";
    public override void Init()
    {
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        AddAction("join", a => { Write("You join the naive game.\n"); return true; });
    }
}
"""


def den(cls, short, tables):
    spawn = "".join(f'        MoveObject(CloneObject("{D}{x}"), Self);\n' for x in tables)
    return f"""// @inherit /std/room
public class {cls} : Room
{{
    public override void Create()
    {{
        ShortDesc = "{short}";
        LongDesc = "A room made for the card table test.";
        Exits["out"] = "/domains/town/square";
        ResetSeconds = 3000;
{spawn}    }}
    public override void Init()
    {{
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        if ((who.Call<string>("QueryName") ?? "").ToLowerInvariant() == "chief" && Present("probe", who) == null) MoveObject(CloneObject("{D}probe"), who);
        AddAction("poke", a => {{ var g = AllInventory(Self).FirstOrDefault(o => o.IsAlive && o.ProgramPath == "{D}highcard"); Write("POKE " + (g == null ? "none" : g.Call<string>("TestHook", "seats", "")) + "\\n"); return true; }});
    }}
}}
"""


PROBE = r"""// @inherit /std/thing
public class CardtestProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { foreach (var v in new[] { "ctest", "ckeep", "cstore", "ctele" }) AddAction(v, Do); }
    private ObjectRef? Who(string name) => Users().FirstOrDefault(u => (u.Call<string>("QueryName") ?? "").ToLowerInvariant() == name.ToLowerInvariant());
    private bool Do(string args)
    {
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (QueryVerb())
        {
            // ctest ROOM PROGRAM WHAT ARGS: the table's test hook
            case "ctest": { var g = AllInventory(LoadObject(w[0])).FirstOrDefault(o => o.IsAlive && o.ProgramPath == w[1]); Write("CT " + (g == null ? "none" : g.Call<string>("TestHook", w[2], string.Join(" ", w.Skip(3)))) + "\n"); return true; }
            case "ckeep": Write("KEEP " + (Who(w[0])!.Call<string?>("QueryKeepsake", w[1]) ?? "-") + "\n"); return true;
            case "cstore": Write("STORE " + (LoadObject("/secure/domaindata").Call<string?>("Query", w[0]) ?? "-") + "\n"); return true;
            case "ctele": MoveObject(Who(w[0])!, LoadObject(w[1])); Write("TELE ok\n"); return true;
        }
        return false;
    }
}
"""


def val(out, tag):
    m = re.search(tag + r" (\S*)", out)
    return m.group(1) if m else out.strip()[-200:]


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-cardtable-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "cardtest"), exist_ok=True)
    h.write(mudlib, D + "highcard", HIGHCARD)
    h.write(mudlib, D + "other", OTHER)
    h.write(mudlib, D + "naive", NAIVE)
    h.write(mudlib, D + "probe", PROBE)
    h.write(mudlib, D + "den", den("CardtestDen", "Card Den", ["highcard"]))
    h.write(mudlib, D + "den2", den("CardtestDen2", "Two Tables", ["naive", "highcard", "other"]))
    proc, log = t.start_driver(work, mudlib)
    clients = []
    try:
        chief = t.GClient("chief", supports=SUPPORTS)
        chief.read_until("> ")
        check("setup: chief becomes level 10", chief.command("promote " + h.SECRET), "level 10 wizard")
        chief.command("goto " + D + "den")
        t.drain(chief, 0.3)
        check("setup: chief has the probe", chief.command("i"), "probe")

        def hook(what, *args, room=D + "den", prog=D + "highcard"):
            return val(chief.command(f"ctest {room} {prog} {what} " + " ".join(str(a) for a in args)), "CT")

        people = {}
        for name, sup in (("amy", SUPPORTS), ("bob", SUPPORTS), ("cal", ("Char 1", "Room 1")), ("dee", SUPPORTS), ("eve", SUPPORTS)):
            c = t.GClient(name, supports=sup)
            c.read_until("> ")
            people[name] = c
            clients.append(c)
            chief.command(f"ctele {name} {D}den")
            t.quiet(c, 0.3)
        amy, bob, cal, dee, eve = (people[n] for n in ("amy", "bob", "cal", "dee", "eve"))

        # ================================================================ the test hook
        check("hook: refused to a player who is no wizard", amy.command("poke"), "POKE refused")
        check("hook: answers a level 10 wizard", chief.command("poke"), "POKE ||", absent=("refused",))
        check("hook: through the probe too", hook("seats"), "||")
        hook("clock", 10)   # every clock and the watch at a tenth: 20 s is 2 s

        # ================================================================ seats
        since = {n: c.mark() for n, c in people.items()}
        check("seats: Amy sits down", amy.command("join"), "You take a seat at the High Card table.")
        check("seats: the table is in the room", bob.command("look"), "High Card table is here.")
        check("seats: Bob sits down", bob.command("join"), "You take a seat at the High Card table.")
        check("seats: a second join is refused", amy.command("join"), "You are at the High Card table already.")
        check("seats: both seated", hook("seats"), "amy,bob||")
        tab = amy.wait(PKG + "Table", lambda v: len(v.get("players", [])) == 2, since=since["amy"])
        check("panel: Amy's client gets the table, as a player, with both seats", repr(tab), "'seat': 'player'", "'you': 'amy'", "'game': 'High Card'", "'id': 'bob'")
        check("panel: and her own hand", repr(amy.wait(PKG + "Hand", since=since["amy"])), "'card': 0", "'you': 'amy'")

        # ================================================================ onlookers
        check("watch: Dee watches", dee.command("watch"), "You watch the High Card table.")
        check("watch: twice is refused", dee.command("watch"), "You are already watching.")
        check("watch: the hook lists her", hook("seats"), "amy,bob||dee")
        check("panel: Dee gets the table as an onlooker", repr(dee.wait(PKG + "Table", lambda v: v.get("seat") == "watching", since=since["dee"])), "'seat': 'watching'", "'you': 'dee'")

        # ================================================================ a hand
        hook("deck", "5 12 9")
        out = amy.command("deal")
        check("hand: Amy deals and has the first move", out, "The cards are cut.  It is Amy's move.")
        check("hand: Bob may not move out of turn", bob.command("pick"), "It is not your move.")
        check("hand: Amy may not stand up in a hand", amy.command("unjoin"), "You must wait until this hand is finished.")
        check("hand: Cal joins during the hand and waits", cal.command("join"), "You will play from the next hand.")
        check("hand: the seat limit counts the waiting", eve.command("join"), "Every seat at the High Card table is taken.")
        check("hand: the hook shows the waiting list", hook("seats"), "amy,bob|cal|dee")
        since = {n: c.mark() for n, c in people.items()}
        check("hand: Amy takes a card", amy.command("pick"), "Amy takes a 5.")
        check("hand: Bob takes his", bob.command("pick"), "Bob takes a 12.", "Bob wins with 12.")
        over = amy.wait(PKG + "Over", since=since["amy"])
        check("panel: Amy gets the over package", repr(over), "'reason': 'win'", "'winner': 'bob'")
        check("panel: the onlooker gets it too", repr(dee.wait(PKG + "Over", since=since["dee"])), "'winner': 'bob'")
        dee.pump(0.6)
        check("panel: the onlooker never got a hand", str(len(dee.of(PKG + "Hand"))), "0")
        check("panel: the client without Game got nothing of the table", str(len([p for p, _ in cal.frames if p.startswith("Game")])), "0")
        tab = dee.wait(PKG + "Table", lambda v: v.get("event") == "Bob wins.", since=since["dee"])
        check("panel: the table after a hand carries the over line as its event", repr(tab), "'event': 'Bob wins.'", "'on': False")
        seqs = [v["seq"] for p, v in amy.frames if p.startswith(PKG)]
        check("panel: every package's seq rises", str(all(b > a for a, b in zip(seqs, seqs[1:])) and len(seqs) > 3), "True")
        hands_amy = [v for p, v in amy.frames if p == PKG + "Hand"]
        check("panel: every hand Amy got was her own", str(all(v.get("you") == "amy" for v in hands_amy)), "True")
        check("panel: Bob's card (12) is in no hand Amy got", str(any(v.get("card") == 12 for v in hands_amy)), "False")

        # ================================================================ the helpers: keepsakes and the store, under the game's domain
        check("keepsake: the winner's tally", val(chief.command("ckeep bob cardtest.score"), "KEEP"), "1:1")
        check("keepsake: the other's", val(chief.command("ckeep amy cardtest.score"), "KEEP"), "1:0")
        check("store: the domain's store has the winner", val(chief.command("cstore winners"), "STORE"), "bob")

        # ================================================================ the next hand: the waiting are seated; the clock
        hook("deck", "3 4 2")
        check("next: a new deal seats those waiting", amy.command("deal"), "The cards are cut.")
        check("next: Cal is seated", hook("seats"), "amy,bob,cal||dee")
        amy.command("pick")
        bob.command("pick")
        out = t.quiet(amy, 3.5)
        check("clock: Cal, too slow, passes when the clock runs out", out, "Cal is too slow, and passes.", "Bob wins with 4.")

        # ================================================================ someone gone for the grace time
        hook("grace", 1500)
        hook("clock", 100)
        hook("deck", "7 8 9")
        amy.command("deal")
        amy.command("pick")
        chief.command(f"ctele bob /domains/town/square")
        t.quiet(bob, 0.3)
        out = t.quiet(amy, 4.0)
        check("gone: Bob, gone on his move, is taken out", out, "Bob has gone, and is taken out of the High Card game.")
        check("gone: the game's TakenOut moves the turn on", out, "It is Cal's move.")
        check("gone: his seat is free", hook("seats"), "amy,cal||dee")
        cal.command("pick")
        t.quiet(amy, 0.5)
        check("gone: the hand ends with those left", hook("state"), "off")
        chief.command(f"ctele bob {D}den")
        t.quiet(bob, 0.3)

        # ================================================================ gone packages
        since = {n: c.mark() for n, c in people.items()}
        check("gone: Amy stands up", amy.command("unjoin"), "You leave the High Card table.")
        check("panel: her client is told she has gone", repr(amy.wait(PKG + "Gone", since=since["amy"])), "'reason': 'unjoined'")
        check("gone: Dee stops watching", dee.command("unwatch"), "You stop watching the High Card table.")
        check("panel: her client is told", repr(dee.wait(PKG + "Gone", since=since["dee"])), "'reason': 'unwatched'")
        check("gone: unwatch twice is refused", dee.command("unwatch"), "You are not watching.")

        # ================================================================ the rate
        dee.command("watch")
        t.quiet(dee, 1.2)
        since = dee.mark()
        start = time.time()
        for _ in range(4):
            amy.command("join")
            amy.command("unjoin")
        burst = time.time() - start
        dee.pump(2.0)
        tables = dee.of(PKG + "Table", since)
        check(f"rate: eight changes in {burst:.1f} s reach the onlooker as at most four tables a second", str(len(tables) <= 4 * (int(burst) + 2) and len(tables) < 8), "True")
        check("rate: the last table is the state at the end (Amy not seated)", str(tables and not any(p.get("id") == "amy" for p in tables[-1].get("players", []))), "True")

        # ================================================================ two tables in one room
        for n in ("amy", "bob", "cal", "eve"):
            people[n].command("unjoin")
        dee.command("unwatch")
        for n in ("amy", "bob"):
            chief.command(f"ctele {n} {D}den2")
            t.quiet(people[n], 0.3)
        check("shared: a bare join with other tables here is left to the older table, which takes any join", amy.command("join"), "You join the naive game.", absent=("You take a seat",))
        check("shared: join other sits at the other table", amy.command("join other"), "You take a seat at the Other table.")
        check("shared: join highcard sits at High Card", amy.command("join highcard"), "You take a seat at the High Card table.")
        check("shared: High Card's seats", hook("seats", room=D + "den2"), "amy||")
        check("shared: a refusal of an addressed table is its own answer, not passed to the older table's join", amy.command("join highcard"),
              "You are at the High Card table already.", absent=("naive",))
        check("shared: the other's seats", hook("seats", room=D + "den2", prog=D + "other"), "amy||")
        check("shared: unjoin other leaves only that table", amy.command("unjoin other"), "You leave the Other table.")
        check("shared: still at High Card", hook("seats", room=D + "den2"), "amy||")
        check("shared: the same for a bare join by someone at the table", amy.command("join"), "You are at the High Card table already.", absent=("naive",))
        check("shared: a bare unjoin is for the table she is at", amy.command("unjoin"), "You leave the High Card table.")
        check("shared: watch high card (two words)", bob.command("watch high card"), "You watch the High Card table.")
        check("shared: a bare unwatch by an onlooker", bob.command("unwatch"), "You stop watching the High Card table.")
        check("shared: the hook's reset clears the table", hook("reset", room=D + "den2"), "ok")
        check("shared: no one is left there", hook("seats", room=D + "den2"), "||")

        for c in clients + [chief]:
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
    print("\nAll card table checks passed.")


if __name__ == "__main__":
    main()
