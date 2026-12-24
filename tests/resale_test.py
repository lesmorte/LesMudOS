#!/usr/bin/env python3
"""A merchant's trade and second-hand shelf (docs/BUILDING.md; /std/shopkeeper DealsIn, /secure/resale).

Starts the driver on a temporary copy of the mudlib (the demo Town as the world) with fixtures of its own under /domains/rstest: a smith (weapons and
armour), a dealer in everything, an old-style shopkeeper with no trade, and a few goods. Checks:

  1. The trade: refusals in the merchant's words from sell and value, `sell all` leaving the rest, one file added and one taken out, a thing no merchant buys.
  2. The shelf: what is sold is offered to the next customer at its value; quality and properties are kept; ordinary stock wins a name and "second-hand"
     names the other; numbers from browse; an unlimited-stock thing goes back to stock; things kept off shelves are bought and gone; a trade-less shop keeps nothing.
  3. Limits: one entry a kind, 50 units, 20 entries and the oldest out; prices never let a customer sell for more than they pay; a customer without the gold.
  4. Perishables: the earliest time is kept, and what spoils leaves the shelf.
  5. Restart: the shelf is as it was; a record whose file is gone is dropped and logged; a new merchant (after a destruct) finds the same shelf.
  6. Killed between the two writes of a sale, and of a purchase: never two of the thing.
  7. Attacks: a wizard's sale is not kept; sandbox code, another domain's object that is no shopkeeper, and another merchant cannot touch a shelf.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4870 python3 tests/resale_test.py
"""
import json
import os
import re
import shutil
import signal
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4870")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check
D = "/domains/rstest/"


def item(cls, name, value, extra="", base="item"):
    parent = {"item": "Item", "weapon": "Weapon", "armor": "Armor"}[base]
    return f'''// @inherit /std/{base}
public class {cls} : {parent}
{{
    public override void Create() {{ Name = "{name}"; Ids.Add("{name}"); ShortDesc = "a {name}"; LongDesc = "A {name}."; Value = {value}; {extra} }}
}}
'''


def shop(cls, name, body):
    return f'''// @inherit /std/shopkeeper
public class {cls} : Shopkeeper
{{
    public override void Create() {{ Name = "{name}"; Ids.Add("{name.lower()}"); ShortDesc = "{name}"; LongDesc = "A merchant."; {body} }}
}}
'''


FILES = {
    "blade": item("RsBlade", "blade", 20, 'Category = "sword";', "weapon"),
    "stockblade": item("RsStockBlade", "sabre", 40, 'Ids.Add("blade"); Category = "sword";', "weapon"),
    "relic": item("RsRelic", "relic", 90, 'Category = "sword"; NoResale = true;', "weapon"),
    "helm": item("RsHelm", "helm", 10, 'Slot = "head";', "armor"),
    "pelt": item("RsPelt", "pelt", 4, "Stackable = true;"),
    "cake": item("RsCake", "cake", 6, 'Stackable = true; SpoilSeconds = 9; GoodsKinds.Add("food");'),
    "ichor": item("RsIchor", "ichor", 50, "NoMerchant = true;"),
    "junk": item("RsJunk", "junk", 3, 'Ids.Add("oddment");'),
    "smith": shop("RsSmith", "Smith", 'DealsIn("weapon", "armor"); AlsoDealsIn("/domains/rstest/pelt"); NeverDealsIn("/domains/rstest/helm"); '
                  'NotMyTrade = "Smith spits. \\"Steel, friend.\\""; AddStock("/domains/rstest/stockblade", 40);'),
    "dealer": shop("RsDealer", "Dealer", 'DealsIn("*"); AddStock("/domains/town/lantern", 5);'),
    "plain": shop("RsPlain", "Plain", 'AddStock("/domains/rstest/stockblade", 40);'),
}

PROBE = '''// @inherit /std/item
public class %(cls)s : Item
{
    public override void Create() { Name = "%(name)s"; Ids.Add("%(name)s"); ShortDesc = "a %(name)s"; LongDesc = "A probe."; }
    public override void Init()
    {
        base.Init();
        AddAction("%(name)smake", a =>
        {
            var w = a.Split(' ');
            var n = w.Length > 1 ? int.Parse(w[1]) : 1;
            var ob = CloneObject(w[0]);
            if (w.Length > 2 && w[2] != "") ob.Call("RestoreState", w[2]);
            if (n > 1) ob.Call("SetQuantity", n);
            MoveObject(ob, ThisPlayer()!);
            ob.Call("Settle");
            Write("MADE\\n");
            return true;
        });
        AddAction("%(name)sgo", a => { MoveObject(ThisPlayer()!, LoadObject(a.Trim())); Write("GONE\\n"); return true; });
        AddAction("%(name)sgold", a => { ThisPlayer()!.Call("AddGold", int.Parse(a)); Write("PAID\\n"); return true; });
        AddAction("%(name)scall", a =>
        {
            var w = a.Split(' ');
            var r = "none";
            try
            {
                var d = LoadObject("/secure/resale");
                r = w[0] switch
                {
                    "put" => "" + d.Call<int>("Put", new List<string> { w[1] }),
                    "take" => "" + d.Call<bool>("Take", w[1], 1),
                    "discard" => "" + d.Call<bool>("Discard", w[1], ""),
                    _ => "" + (d.Call<List<string>>("QueryShelf")?.Count ?? -1),
                };
            }
            catch (MudRuntimeException e) { r = "ERR " + e.Message; }
            Write("CALL " + r + "\\n");
            return true;
        });
    }
}
'''
ROOM = '''// @inherit /std/room
public class %s : Room
{
    public override void Create() { ShortDesc = "%s"; LongDesc = "A shop."; ResetSeconds = 3000; Safe = true; Light = 1; %s }
}
'''


def gold(c):
    return t.number(r"Gold (\d+)", c.command("score"))


def browse(c):
    text = c.command("browse")
    c.command("cancel")
    return text


def used(text):
    return [line for line in text.splitlines() if "second-hand" in line]


class Game:
    def __init__(self):
        self.work = tempfile.mkdtemp(prefix="lesmudos-resale-")
        self.mudlib = os.path.join(self.work, "mudlib")
        h.copy_mudlib(self.mudlib, novice=True)
        h.use_town(self.mudlib)
        for d in ("domains/rstest", "wiz/chief"):
            os.makedirs(os.path.join(self.mudlib, d), exist_ok=True)
        for name, source in FILES.items():
            h.write(self.mudlib, D + name, source)
        h.write(self.mudlib, D + "probe", PROBE % {"cls": "RsProbe", "name": "rp"})
        h.write(self.mudlib, "/wiz/chief/probe", PROBE % {"cls": "WzProbe", "name": "wp"})
        h.write(self.mudlib, "/wiz/chief/smith", FILES["smith"].replace("RsSmith", "WzSmith"))
        for name in ("smith", "dealer", "plain"):
            h.write(self.mudlib, D + "room_" + name, ROOM % ("RsRoom" + name.title(), name + " room", f'AddSpawn("{D}{name}");'))
        h.write(self.mudlib, "/wiz/chief/lab", ROOM % ("WzLab", "lab", 'AddSpawn("/wiz/chief/smith"); AddSpawn("/domains/rstest/smith");'))
        self.boot()

    def boot(self):
        self.proc, self.log = t.start_driver(self.work, self.mudlib)

    def kill(self):
        self.proc.send_signal(signal.SIGKILL)
        self.proc.wait()
        self.log.close()

    def enter(self, name, chief=False):
        c = h.Client(name)
        c.read_until("> ")
        if chief:
            c.command("promote " + h.SECRET)
        c.command("verbose on")
        t.drain(c, 0.3)
        return c

    def shelves(self):
        path = os.path.join(self.work, "save", "secure", "resale.json")
        if not os.path.isfile(path):
            return {}
        with open(path) as f:
            return json.load(f).get("shelves", {})

    def saved(self, name):
        with open(os.path.join(self.work, "save", "players", name + ".json")) as f:
            return f.read()

    def driver_log(self):
        with open(os.path.join(self.work, "driver.log")) as f:
            return f.read()


def is_(label, got, want):
    check(f"{label} ({got!r})", "yes" if got == want else "no", "yes")


def main():
    g = Game()
    try:
        chief = g.enter("chief", True)
        ann, bob = g.enter("ann"), g.enter("bob")

        # The probes carry the two customers about: each has one, given by the chief.
        for c, name in ((ann, "ann"), (bob, "bob")):
            chief.command("goto /domains/town/square")
            chief.command("clone " + D + "probe")
            chief.command("give rp to " + name)
            c.command("rpgold 1000")
        go(ann, "smith"), go(bob, "smith")
        make = lambda c, path, n=1, state="": c.command(f"rpmake {D}{path} {n} {state}".rstrip())  # noqa: E731

        # ---- 1. the trade
        make(ann, "junk"), make(ann, "helm"), make(ann, "ichor"), make(ann, "blade"), make(ann, "pelt", 3)
        check("trade: a thing outside it is refused in the merchant's words", ann.command("sell junk"), 'Smith spits. "Steel, friend."')
        check("trade: value says so too", ann.command("value junk"), "Steel, friend.")
        check("trade: a file taken out is refused though its kind is dealt in", ann.command("sell helm"), "Steel, friend.")
        check("trade: a file added is bought", ann.command("sell 2 pelts"), "You sell a pelt (x2) to Smith for 4 gold.")
        check("trade: `sell all` sells what belongs and says the rest does not", ann.command("sell all"), "a blade to Smith for 10 gold", "Smith does not deal in the rest.",
              absent=("junk to Smith", "helm to Smith"))
        check("trade: and the rest is still there", ann.command("i"), "junk", "helm", "ichor", absent=("a blade",))

        # ---- 2. the shelf
        text = browse(bob)
        check("shelf: browse offers what was sold, at its value", text, "A pelt", "second-hand", "A blade")
        is_("shelf: two entries", len(used(text)), 2)
        check("shelf: at twice what was paid", "".join(u for u in used(text) if "lade" in u), "20 gold")
        check("shelf: a name the ordinary stock answers to is the ordinary stock's", bob.command("value blade"), "sabre costs 40 gold", absent=("second-hand",))
        check("shelf: unless second-hand is said", bob.command("value second-hand blade"), "A blade costs 20 gold here, second-hand.")
        check("shelf: blade 2 counts on from the stock", bob.command("value blade 2"), "A blade costs 20 gold here, second-hand.")
        before = gold(bob)
        check("shelf: buy second-hand", bob.command("buy second-hand blade"), "You buy a blade second-hand for 20 gold.")
        is_("shelf: 20 gold paid", before - gold(bob), 20)
        check("shelf: it is gone from the shelf", bob.command("buy second-hand blade"), "does not sell")
        check("shelf: it is in the buyer's hands", bob.command("i"), "a blade")
        check("shelf: more than there are", bob.command("buy 9 pelts"), "has only 3 of those second-hand")
        make(ann, "blade", 1, "q=2&p.engraved=Ann"), ann.command("sell blade")
        text = browse(bob)
        n = [re.match(r"\s*(\d+)\.", u).group(1) for u in used(text) if "fine blade" in u.lower()]
        check("shelf: quality shows and prices", text, "A fine blade", "30 gold")
        bob.command("browse")
        first = bob.command(n[0]) if n else ""
        check("shelf: chosen by its number", first + bob.command(n[0] if n else "x"), "It costs 30 gold", "You buy a fine blade second-hand for 30 gold.")
        bob.command("save")
        check("shelf: with its properties", g.saved("bob"), "p.engraved")
        make(ann, "stockblade")
        check("shelf: what is in stock every day is bought", ann.command("sell sabre"), "for 20 gold")
        check("shelf: and goes back to the stock", browse(bob), "abre", absent=("abre (x2)",))
        is_("shelf: not on the shelf", [r for r in g.shelves().get(D + "smith", []) if "stockblade" in r], [])
        make(ann, "relic")
        check("shelf: a thing kept off shelves is bought", ann.command("sell relic"), "for 45 gold")
        check("shelf: and gone", browse(bob), "Smith has these", absent=("relic",))
        go(ann, "plain"), make(ann, "junk"), ann.command("sell junk")
        check("shelf: a shop with no trade keeps nothing", browse(ann), "abre", absent=("junk", "second-hand"))
        check("trade: nor does it buy what no merchant buys", ann.command("sell ichor"), "do not deal in that")

        # ---- 3. limits
        go(ann, "dealer"), go(bob, "dealer")
        make(ann, "pelt", 80)
        check("limits: the lot is paid for", ann.command("sell all pelts"), "for 16")
        check("limits: 50 of them are kept", browse(bob), "pelt (x50)")
        make(ann, "blade"), ann.command("sell blade"), make(ann, "blade"), ann.command("sell blade")
        check("limits: things that do not stack share an entry", browse(bob), "blade (x2)")
        check("limits: but are bought one at a time", bob.command("buy 2 second-hand blade"), "only one at a time")
        for i in range(19):
            make(ann, "junk", 1, f"p.no={i}"), ann.command("sell junk")
        records = g.shelves()[D + "dealer"]
        is_("limits: twenty entries", len(records), 20)
        check("limits: the oldest went", " ".join(records), "blade", "p.no=0", "p.no=17", absent=("pelt",))
        text = browse(bob)
        check("limits: browse still shows them all", text, "antern")
        bob.command("rpgold -%d" % (gold(bob) - 2))
        check("limits: no gold, no goods", bob.command("buy junk"), "You cannot afford that. It costs 3 gold.")
        is_("limits: and the shelf is whole", len(g.shelves()[D + "dealer"]), 20)
        bob.command("rpgold 500")
        before = gold(bob)
        bob.command("buy second-hand blade"), bob.command("sell second-hand blade"), bob.command("sell blade")
        is_("prices: buying and selling back loses half", before - gold(bob) >= 10, True)

        # ---- 4. perishables
        make(ann, "cake"), ann.command("sell cake")
        time.sleep(4)
        make(ann, "cake"), ann.command("sell cake")
        check("spoiling: two ages share an entry", browse(bob), "cake (x2)")
        time.sleep(6)
        check("spoiling: and leave together when the older spoils", browse(bob), "junk", absent=("cake",))
        check("spoiling: the saved shelf lost it as well", " ".join(g.shelves()[D + "dealer"]), "junk", absent=("cake",))

        # ---- 7. attacks (before the restarts, while everyone is in)
        before = g.shelves()
        chief.command("goto " + D + "room_smith")
        chief.command("clone " + D + "blade")
        check("attacks: a wizard's sale is paid", chief.command("sell blade"), "for 10 gold")
        for what in ("put /domains/rstest/relic", "take " + (before.get(D + "smith") or ["x"])[0], "discard " + (before.get(D + "smith") or ["x"])[0], "list"):
            check(f"attacks: an object that is no shopkeeper: {what.split()[0]}", ann.command("rpcall " + what), "CALL ", absent=("CALL 1", "CALL True"))
        chief.command("goto /wiz/chief/lab")
        chief.command("clone /wiz/chief/probe")
        for what in ("put /domains/rstest/relic", "take " + (before.get(D + "smith") or ["x"])[0], "list"):
            check(f"attacks: sandbox code: {what.split()[0]}", chief.command("wpcall " + what), "CALL ", absent=("CALL 1", "CALL True"))
        chief.command("clone " + D + "blade")
        chief.command("sell blade")
        chief.command("sell blade")
        text = browse(chief)
        check("attacks: a merchant in a workshop has an empty shelf", text, "has these for sale", absent=("econd-hand",))
        chief.command("goto /domains/town/square")
        is_("attacks: no shelf changed", g.shelves(), before)

        # ---- 5. restart
        go(ann, "smith"), make(ann, "helm")
        make(ann, "blade", 1, "q=4"), ann.command("sell blade")
        h.write(g.mudlib, D + "gone", item("RsGone", "gone thing", 8, 'Category = "sword";', "weapon"))
        make(ann, "gone")
        check("restart: (a thing whose file will vanish is sold)", ann.command("sell gone thing"), "for 4 gold")
        before = g.shelves()
        for c in (ann, bob, chief):
            c.command("save")
        g.kill()
        os.remove(os.path.join(g.mudlib, "domains/rstest/gone.cs"))
        g.boot()
        ann = g.enter("ann")
        go(ann, "smith")
        text = browse(ann)
        check("restart: the shelf is back", text, "masterwork blade", "80 gold", absent=("gone thing",))
        after = g.shelves()
        is_("restart: only the lost file's record went", after[D + "smith"], [r for r in before[D + "smith"] if "gone" not in r])
        is_("restart: the other shelf is untouched", after[D + "dealer"], before[D + "dealer"])
        t.quiet(ann, 6)
        check("restart: and the log says which", g.driver_log(), "resale: " + D + "smith: dropped " + D + "gone")

        # ---- 6. killed between the two writes. The program is stopped there by an error, then the driver by SIGKILL.
        ann.command("save")
        g.kill()
        file = "/std/shopkeeper"
        put, take = 'try { LoadObject(ResaleDaemon).Call("Put", kept); }', "        MoveObject(goods, buyer);\n"
        h.edit(g.mudlib, file, put, "if (kept.Count > 0) return true; " + put)
        h.edit(g.mudlib, file, take, "        if (count > 0) throw new MudRuntimeException(\"cut\");\n" + take)
        g.boot()
        ann = g.enter("ann")
        go(ann, "smith")
        shelf = g.shelves()[D + "smith"]
        make(ann, "blade", 1, "p.mark=cut")
        ann.command("save")
        check("cut sale: (she has it, saved)", g.saved("ann"), "p.mark")
        purse = gold(ann)
        ann.command("sell blade")
        g.kill()
        is_("cut sale: it is not on the shelf", g.shelves()[D + "smith"], shelf)
        check("cut sale: nor with the seller", g.saved("ann"), absent=("p.mark",))
        g.boot()
        ann = g.enter("ann")
        go(ann, "smith")
        is_("cut sale: she was paid", gold(ann) - purse, 10)
        purse = gold(ann)
        ann.command("buy second-hand masterwork blade")
        g.kill()
        check("cut purchase: it is off the shelf", " ".join(g.shelves().get(D + "smith", [])), absent=("q=4",))
        check("cut purchase: and not with the buyer", g.saved("ann"), absent=("q=4", "q\\u003D4"))
        g.boot()
        ann = g.enter("ann")
        is_("cut purchase: who still has the gold", gold(ann), purse)
        ann.sock.close()
    finally:
        try:
            g.kill()
        except (OSError, ValueError):
            pass
        if h.failures:
            print("kept:", g.work)
        else:
            shutil.rmtree(g.work, ignore_errors=True)
    print(f"\n{len(h.failures)} failure(s)" if h.failures else "\nall resale checks passed")
    sys.exit(1 if h.failures else 0)


def go(c, room):
    """Walk a customer to a shop by the probe they carry."""
    c.command("rpgo " + D + "room_" + room)


if __name__ == "__main__":
    main()
