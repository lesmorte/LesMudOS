#!/usr/bin/env python3
"""Factions and standing (docs/BUILDING.md, "Factions and standing"; /secure/factions, /std/faction).

Starts the driver on a temporary copy of the mudlib with five invented factions in /factions and a few people, goods and rooms under /domains/fctest. Checks:

  1. Tiers at their boundaries, the lines a character reads, the bottom, titles given and withdrawn.
  2. Discovery: a faction met by talking or asking; one hidden and never named to who has not met it; the start bump.
  3. Spillover: over the threshold only, to known factions only, not below its floor, not a second time.
  4. Repeats of a keyed gain; donations (price, day's bands, cap, the wrong person); the next day.
  5. Attacking and killing a faction's own, one the faction would not miss, and an enemy of the faction.
  6. Shops (prices, refusal, goods kept for friends), an item, an exit, a topic, a contact's figures, a clerk's, the ledger to read.
  7. Wizards, sandbox code, and a caller outside the trusted trees.
  8. Quests: paid once, and paid later to who finished before; everything after a restart.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4818 python3 tests/faction_test.py
"""
import json
import os
import shutil
import signal
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4818")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402

check = h.check
D = "/domains/fctest/"


def faction(cls, fid, name, short, known, hidden=False, relations="", titles=("", "", ""), plural=False, order=1):
    return f'''// @inherit /std/faction
public class {cls} : Faction
{{
    public override void Create()
    {{
        FactionId = "{fid}"; FactionName = "{name}"; ShortName = "{short}"; Motto = "We {fid}"; WhereFound = "Met at the {fid} house.";
        StartsKnown = {str(known).lower()}; Hidden = {str(hidden).lower()}; Plural = {str(plural).lower()}; SortOrder = {order};
        Relations = new Dictionary<string, int> {{ {relations} }};
        Remarks = new[] {{ "", "Hostile {fid} words.", "Cold {fid} words.", "", "Warm {fid} words.", "Trusting {fid} words.", "Honoring {fid} words.", "", "" }};
        TitleHonored = "{titles[0]}"; TitleExalted = "{titles[1]}"; TitleLegendary = "{titles[2]}";
    }}
}}
'''


FACTIONS = {
    "anvil": faction("FcAnvil", "anvil", "The Anvil Company", "the Company", True, titles=("Friend of the Anvil", "Hammer of the Anvil", "Lord of the Anvil"),
                     relations='{ "riders", 10 }, { "millers", -20 }, { "veiled", 50 }, { "weavers", 10 }'),
    "riders": faction("FcRiders", "riders", "The Free Riders", "the Riders", True, relations='{ "anvil", 50 }, { "millers", 50 }', plural=True, order=2),
    "millers": faction("FcMillers", "millers", "The Millers' League", "the League", True, order=3),
    "weavers": faction("FcWeavers", "weavers", "The Weavers", "the Weavers", False, plural=True, order=4),
    "veiled": faction("FcVeiled", "veiled", "The Veiled Hand", "the Hand", False, hidden=True, order=5),
}
CONFIG = '''public class FcConfig : MudObject
{
    public string QueryStartBumpFaction() => "anvil";
    public int QueryStartBumpAmount() => 100;
    public Dictionary<string, string> QueryQuestStanding() => new() { ["fc-errand"] = "anvil 200|for the errand", ["fc-quiet"] = "anvil 60 only;millers 70 only" };
}
'''
def npc(cls, name, body, base="npc", extra=""):
    parent = {"npc": "Npc", "shopkeeper": "Shopkeeper", "monster": "Monster"}[base]
    return f'''// @inherit /std/{base}
public class {cls} : {parent}
{{
    public override void Create() {{ Name = "{name}"; Ids.Add("{name.lower()}"); ShortDesc = "{name}"; LongDesc = "One for the test."; {body} }}
{extra}}}
'''


def thing(cls, name, extra, base="Item"):
    return f'''// @inherit /std/{base.lower()}
public class {cls} : {base}
{{
    public override void Create() {{ Name = "{name}"; Ids.Add("{name}"); ShortDesc = "a {name}"; LongDesc = "A {name}."; {extra} }}
}}
'''


MOB = "Level = 1; MaxVitality = Vitality = %d; DamageMin = DamageMax = 1;"
FILES = {
    "clerk": npc("FcClerk", "Clerk", 'Faction = "anvil"; StandingClerk = true; AddChat("Next.");'),
    "envoy": npc("FcEnvoy", "Envoy", 'Faction = "anvil"; StandingContact = true; TakesDonations = true; AddChat("Good day."); '
                 'AddTopic("vault", "Under the stairs.", "anvil", "trusted");'),
    "rider": npc("FcRider", "Rider", 'Faction = "riders"; StandingContact = true; TakesDonations = true; AddChat("Hey.");'),
    "weaver": npc("FcWeaver", "Weaver", 'Faction = "weavers"; AddChat("Mind the loom.");'),
    "stranger": npc("FcStranger", "Stranger", 'Faction = "veiled"; AddChat("Hush.");'),
    "smith": npc("FcSmith", "Smith", 'Faction = "anvil"; AddChat("Buy."); AddStock("/domains/fctest/hammer", 100); AddStock("/domains/fctest/charm", 200, "trusted");', "shopkeeper"),
    "hammer": thing("FcHammer", "hammer", 'Value = 100; Category = "mace"; DamageMin = DamageMax = 9; ToHit = 100;', "Weapon"),
    "charm": thing("FcCharm", "charm", 'Slot = "neck"; Value = 200; RequireStanding("anvil", "trusted");', "Armor"),
    "token": thing("FcToken", "token", 'Slot = "neck"; Value = 1; RequireStanding("veiled", "friendly");', "Armor"),
    "guard": npc("FcGuard", "Guard", MOB % 400 + ' Faction = "anvil";', "monster"),
    "recruit": npc("FcRecruit", "Recruit", MOB % 1 + ' Faction = "anvil";', "monster"),
    "deserter": npc("FcDeserter", "Deserter", MOB % 1 + ' Faction = "anvil"; FactionOutcast = true;', "monster"),
    "rat": npc("FcRat", "Rat", MOB % 1 + ' EnemyOf("millers", 20, "bounty.rats");', "monster"),
    "book": '''// @inherit /std/reputation_ledger
public class FcBook : ReputationLedger
{
    public override void Create() { base.Create(); FactionId = "anvil"; }
}
''',
    "hall": t.room("FcHall", "Hall", {"north": D + "vault", "south": D + "yard"}, 'StandingExit("north", "anvil", "friendly", "The door is for friends."); Light = 1;\n'
                   + "".join(f'AddSpawn("{D}{n}");' for n in ("clerk", "envoy", "rider", "weaver", "stranger", "smith")) + ' MoveObject(CloneObject("/domains/fctest/book"), Self);\n', True, 3000),
    "vault": t.room("FcVault", "Vault", {"south": D + "hall"}, "Light = 1;\n", True, 3000),
    "yard": t.room("FcYard", "Yard", {"north": D + "hall"}, "Light = 1;\n", False, 3000),
}
PROBE = '''// @inherit /std/item
public class %(cls)s : Item
{
    public override void Create() { Name = "%(name)s"; Ids.Add("%(name)s"); ShortDesc = "a %(name)s"; LongDesc = "A probe."; }
    public override void Init()
    {
        base.Init();
        AddAction("%(name)smake", a => { MoveObject(CloneObject(a.Trim()), a.EndsWith("hammer") || a.EndsWith("charm") || a.EndsWith("token") ? ThisPlayer()! : Environment(ThisPlayer()!)!); Write("MADE\\n"); return true; });
        AddAction("%(name)sgo", a => { MoveObject(ThisPlayer()!, LoadObject(a.Trim())); Write("GONE\\n"); return true; });
        AddAction("%(name)sgold", a => { ThisPlayer()!.Call("AddGold", int.Parse(a)); Write("PAID\\n"); return true; });
        AddAction("%(name)squest", a => { ThisPlayer()!.Call("SetQuest", a.Trim(), 2); Write("DONE\\n"); return true; });
        AddAction("%(name)sadj", a => Try(() =>
        {
            var w = a.Split(' ');
            return LoadObject("/secure/factions").Call<string>(w.Length > 3 && w[3] == "only" ? "AdjustOnly" : "Adjust", ThisPlayer()!, w[0], int.Parse(w[1]), "", w.Length > 2 && w[2] != "-" ? w[2] : "") ?? "null";
        }));
        AddAction("%(name)sat", a => Try(() => LoadObject("/secure/factions").Call<int>("Points", ThisPlayer()!.Call<string>("QueryName")!, a.Trim()) + ";"));
        AddAction("%(name)stier", a => Try(() => LoadObject("/secure/factions").Call<string>("TierName", ThisPlayer()!.Call<string>("QueryName")!, a.Trim()) + ";"));
        AddAction("%(name)sknows", a => Try(() => LoadObject("/secure/factions").Call<bool>("Knows", ThisPlayer()!.Call<string>("QueryName")!, a.Trim()) + ";"));
        AddAction("%(name)smeet", a => Try(() => LoadObject("/secure/factions").Call<bool>("Discover", ThisPlayer()!, a.Trim()) + ";"));
        AddAction("%(name)sgift", a => Try(() => LoadObject("/secure/factions").Call<int>("Donate", ThisPlayer()!, a.Trim(), 100) + ";"));
        AddAction("%(name)stitle", a => Try(() => LoadObject("/secure/renown").Call<bool>("GrantTitle", ThisPlayer()!.Call<string>("QueryName")!, a.Trim()) + ";"));
    }
    private bool Try(Func<string> f)
    {
        string r;
        try { r = f(); } catch (MudRuntimeException e) { r = "ERR " + e.Message; }
        Write("RESULT " + r + "\\n");
        return true;
    }
}
'''


class Game:
    def __init__(self):
        self.work = tempfile.mkdtemp(prefix="lesmudos-faction-")
        self.mudlib = os.path.join(self.work, "mudlib")
        h.copy_mudlib(self.mudlib, novice=True)
        h.use_town(self.mudlib)
        shutil.rmtree(os.path.join(self.mudlib, "factions"), ignore_errors=True)  # a game's own factions are not the ones tested here
        for d in ("domains/fctest", "wiz/chief", "factions", "events"):
            os.makedirs(os.path.join(self.mudlib, d), exist_ok=True)
        for name, source in FACTIONS.items():
            h.write(self.mudlib, "/factions/" + name, source)
        h.write(self.mudlib, "/factions/config", CONFIG)
        for name, source in FILES.items():
            h.write(self.mudlib, D + name, source)
        h.write(self.mudlib, D + "fp", PROBE % {"cls": "FcProbe", "name": "fp"})
        h.write(self.mudlib, "/wiz/chief/wp", PROBE % {"cls": "WcProbe", "name": "wp"})
        self.boot()

    def boot(self):
        self.proc, self.log = t.start_driver(self.work, self.mudlib)

    def stop(self):
        self.proc.send_signal(signal.SIGTERM)
        self.proc.wait()
        self.log.close()

    def enter(self, name, chief=False):
        c = h.Client(name)
        c.read_until("> ")
        if chief:
            c.command("promote " + h.SECRET)
        c.command("verbose on")
        t.drain(c, 0.5)
        return c

    def ledger(self):
        return os.path.join(self.work, "save", "secure", "factions.json")


def points(c, faction):
    return t.number(r"RESULT (-?\d+);", c.command("fpat " + faction))


def is_(label, got, want):
    check(f"{label} ({got!r})", "yes" if got == want else "no", "yes")


def set_to(c, faction, n):
    return c.command(f"fpadj {faction} {n - points(c, faction)} - only")


def slay(c, what, marker="think", timeout=40):
    c.command(f"fpmake {D}{what}")
    c.send("kill " + what)
    return t.fight_until(c, marker, timeout)


def main():
    g = Game()
    try:
        chief = g.enter("chief", True)
        ann, bob = g.enter("ann"), g.enter("bob")
        for name in ("ann", "bob"):
            chief.command("goto /domains/town/square")
            chief.command(f"clone {D}fp")
            chief.command("give fp to " + name)
        for c in (ann, bob):
            c.command("fpgold 5000")
            c.command("fpgo " + D + "hall")

        # ---- 1 and 2. the start, tiers, discovery
        is_("start: a new character has the bump", points(ann, "anvil"), 100)
        check("standing: the known ones, in order, as words", ann.command("standing"), "The Anvil Company", "Neutral", "The Free Riders", "The Millers' League", absent=("Weavers", "Veiled", "100"))
        check("standing: one, by part of its name", ann.command("standing anvil"), "The Anvil Company: Neutral.", '"We anvil"', "Met at the anvil house.")
        check("standing: the other verbs", ann.command("reputation riders") + ann.command("factions league"), "The Free Riders: Neutral", "The Millers' League: Neutral")
        check("standing: a hidden one is answered as nobody", ann.command("standing veiled"), "You know of nobody by that name.", absent=("Hand",))
        check("standing: an unmet one too", ann.command("standing weavers"), "You know of nobody by that name.")
        for n, tier in ((999, "Neutral"), (1000, "Friendly"), (2999, "Friendly"), (3000, "Trusted"), (5999, "Trusted"), (6000, "Honored"), (9999, "Honored"), (10000, "Exalted"),
                        (19999, "Exalted"), (20000, "Legendary"), (0, "Neutral"), (-1, "Suspicious"), (-500, "Suspicious"), (-501, "Hostile")):
            set_to(bob, "millers", n)
            check(f"tier: {n} is {tier}", bob.command("fptier millers"), f"RESULT {tier};")
        bob.command("fpadj millers -9000 - only")
        is_("tier: nothing below -1,000", points(bob, "millers"), -1000)
        check("lines: better, and a tier crossed", bob.command("fpadj riders 1000 - only"), "The Free Riders think better of you.", "You are now Friendly with the Free Riders.", "ok +1000 Friendly")
        check("lines: worse, and a tier lost", bob.command("fpadj riders -600 - only"), "The Free Riders think less of you.", "The Free Riders now regard you as Neutral.")
        check("lines: one faction thinks", bob.command("fpadj millers 20 - only"), "The Millers' League thinks better of you.")
        check("talk: discovers", ann.command("talk weaver"), "You have learned of the Weavers.", "Mind the loom.")
        check("talk: and only once", ann.command("talk weaver"), "Mind the loom.", absent=("learned",))
        check("ask: discovers", bob.command("ask weaver about wool"), "You have learned of the Weavers.")
        check("standing: a met one is listed", ann.command("standing"), "The Weavers")
        is_("discovery: at 0", points(ann, "weavers"), 0)
        check("item: a hidden faction is not named to who has not met it", ann.command(f"fpmake {D}token") + ann.command("wear token"), "You cannot wear", "known to those it was made for", absent=("Veiled", "Hand"))

        # ---- titles
        check("titles: given at Honored", set_to(ann, "anvil", 6000), "You have earned the title Friend of the Anvil.")
        check("titles: chosen", ann.command("titles friend of the anvil") + ann.command("titles"), "You are using: Friend of the Anvil")
        check("titles: two at once", set_to(ann, "anvil", 20000), "Hammer of the Anvil", "Lord of the Anvil", "You are now Legendary")
        check("titles: withdrawn below", set_to(ann, "anvil", 100), "You may no longer call yourself Friend of the Anvil.")
        check("titles: none left", ann.command("titles"), "no", absent=("Friend of the Anvil",))
        check("titles: nobody else can grant one", ann.command("fptitle Emperor"), "RESULT False;")

        # ---- 3. spillover
        set_to(ann, "millers", 5), set_to(ann, "riders", 0), set_to(ann, "weavers", 0)
        ann.command("fpadj anvil 49")
        is_("spillover: none under the threshold", (points(ann, "riders"), points(ann, "millers")), (0, 5))
        check("spillover: a small share is not worth a line", ann.command("fpadj anvil 50"), "ok +50", absent=("Riders", "League"))
        is_("spillover: a friend's share, and a rival's stops at the floor", (points(ann, "riders"), points(ann, "millers")), (5, 0))
        set_to(ann, "millers", -40)
        out = ann.command("fpadj anvil 1000")
        check("spillover: a larger one is told", out, "The Free Riders think better of you.", absent=("Veiled", "Hand", "learned"))
        is_("spillover: it does not travel on, nor push one that is below", (points(ann, "riders"), points(ann, "millers"), points(ann, "weavers")), (105, -40, 105))
        check("spillover: does not discover", ann.command("fpknows veiled"), "RESULT False;")
        before = points(ann, "riders")
        ann.command("fpadj anvil 500 - only"), ann.command("fpadj anvil -500")
        is_("spillover: not when the story says only, nor for a loss", points(ann, "riders"), before)

        # ---- 4. repeats and gifts
        got = [t.number(r"ok \+(\d+)", ann.command("fpadj weavers 20 job.x")) for _ in range(8)]
        is_("repeats: full, half, a tenth", got, [20, 20, 20, 10, 10, 10, 2, 2])
        is_("repeats: another key starts anew", t.number(r"ok \+(\d+)", ann.command("fpadj weavers 20 job.y")), 20)
        is_("repeats: never less than 1", [t.number(r"ok \+(\d+)", ann.command("fpadj weavers 3 job.x"))], [1])
        set_to(ann, "riders", 0)
        gold = t.score_of(ann)["gold"]
        check("gift: too small", ann.command("donate 9 gold to rider"), "10 gold is the least")
        check("gift: the full price", ann.command("donate 105 gold to rider"), "You give Rider 100 gold", "The Free Riders think better of you for your gift.")
        is_("gift: 10 points for 100 gold", (points(ann, "riders"), gold - t.score_of(ann)["gold"]), (10, 100))
        check("gift: the day's limit", ann.command("donate 3000 to rider"), "You give Rider 1400 gold, which is all")
        is_("gift: 100 points a day", points(ann, "riders"), 100)
        check("gift: then no more", ann.command("donate 100 gold to rider"), "You have done enough for one day.", absent=("You give",))
        check("gift: another who takes them is asked by name", ann.command("donate 10 gold to envoy"), "You give Envoy 10 gold")
        check("gift: more than one has", ann.command("donate 99999 gold to envoy"), "do not have that much gold")
        check("gift: one who takes none", ann.command("donate 10 gold to clerk"), "Donate to whom?")
        check("gift: usage", ann.command("donate much"), "Usage: donate N gold to NPC")
        set_to(bob, "riders", 2995)
        check("gift: the cap", bob.command("donate 500 gold to rider"), "You give Rider 40 gold")
        is_("gift: never to Trusted", points(bob, "riders"), 2999)
        check("gift: not from afar", ann.command("fpgo " + D + "yard") + ann.command("fpgift riders"), "RESULT", absent=("RESULT 100",))
        ann.command("fpgo " + D + "hall")

        # ---- 6. people, shops, things, ways
        set_to(ann, "anvil", 0)
        check("contact: the figure, and what the next tier needs", ann.command("ask envoy about standing"), "The Company holds you at 0: Neutral. Another 1,000 and you will be Friendly among us.")
        check("clerk: all of them, the hidden not", ann.command("ask clerk about my standing"), "The Company: 0, Neutral.", "The Riders: 100, Neutral.", absent=("Hand",))
        check("others: do not know", ann.command("ask weaver about standing"), absent=("holds", "hold you"))
        check("ledger: read", ann.command("read ledger"), "You find your own name", "The Company holds you at 0: Neutral.", "among them")
        check("shop: Neutral pays the price", ann.command("value hammer"), "costs 100 gold")
        check("shop: kept goods are listed with for whom", ann.command("browse"), "charm", "Trusted with the Anvil Company")
        ann.command("cancel")
        check("shop: and not sold", ann.command("buy charm"), "kept for those who are Trusted with the Anvil Company")
        check("way: refused", ann.command("north"), "The door is for friends.")
        check("topic: closed", ann.command("ask envoy about vault"), absent=("Under the stairs",))
        for n, price in ((1000, 95), (3000, 90), (6000, 85), (-1, 125)):
            set_to(ann, "anvil", n)
            check(f"shop: at {n} the price is {price}", ann.command("value hammer"), f"costs {price} gold")
        set_to(ann, "anvil", -600)
        check("shop: Hostile is not served", ann.command("buy hammer") + ann.command("browse") + ann.command("value hammer"), "I do not trade with you.", absent=("You buy", "costs"))
        check("remark: once a visit, before the rest", ann.command("talk envoy"), "Hostile anvil words.", "Good day.")
        check("remark: and not again", ann.command("talk envoy"), "Good day.", absent=("Hostile anvil",))
        set_to(ann, "anvil", 3000)
        check("way: open", ann.command("north"), "Vault")
        ann.command("south")
        check("remark: a new visit", ann.command("talk envoy"), "Trusting anvil words.", "Good day.")
        check("topic: open", ann.command("ask envoy about vault"), "Under the stairs.")
        check("shop: kept goods for a friend", ann.command("buy charm"), "You buy a charm", "180 gold")
        check("item: worn", ann.command("wear charm"), "You put on a charm.")
        set_to(ann, "anvil", 2999)
        check("item: what is worn stays", ann.command("eq") + ann.command("i"), "charm")
        ann.command("remove charm")
        check("item: until it is taken off", ann.command("wear charm"), "You cannot wear a charm.", "Trusted with the Anvil Company")

        # ---- 5. blood
        ann.command(f"fpmake {D}hammer"), ann.command("wield hammer")
        ann.command("fpgo " + D + "yard")
        set_to(ann, "anvil", 2000), set_to(ann, "millers", 0)
        riders = points(ann, "riders")
        ann.command(f"fpmake {D}guard")
        ann.send("kill guard")
        check("blood: an attack", t.fight_until(ann, "raising a hand", 20), "The Anvil Company thinks less of you for raising a hand against one of their own.")
        t.quiet(ann, 5)
        is_("blood: once a fight", points(ann, "anvil"), 1900)
        ann.command("fpgo " + D + "hall"), ann.command("fpgo " + D + "vault")
        chief.command("goto " + D + "yard"), chief.command("dest guard")
        ann.command("fpgo " + D + "yard")
        check("blood: a killing", slay(ann, "recruit", "for killing"), "for killing one of their own", "now regards you as Suspicious")
        is_("blood: down to Suspicious at least, and nobody else minds", (points(ann, "anvil"), points(ann, "riders")), (-1, riders))
        slay(ann, "deserter", "dies"), t.quiet(ann, 2)
        is_("blood: one they would not miss", points(ann, "anvil"), -1)
        check("blood: an enemy of the League", slay(ann, "rat", "better of you"), "The Millers' League thinks better of you for ridding them of")
        is_("blood: worth 20", points(ann, "millers"), 20)

        # ---- 7. who may not
        chief.command("goto " + D + "hall")
        chief.command(f"clone {D}fp")
        check("wizard: wins nothing, and is told once", chief.command("fpadj anvil 100"), "Wizards neither win nor lose standing.", "ignored: wizard")
        check("wizard: told once", chief.command("fpadj anvil 100"), "ignored: wizard", absent=("neither win",))
        chief.command("goto /wiz/chief/workroom"), chief.command("clone /wiz/chief/wp")
        check("sandbox: may not adjust", chief.command("wpadj anvil 500"), "RESULT", absent=("ok +", "ignored"))
        check("sandbox: may not discover", chief.command("wpmeet veiled"), "RESULT", absent=("True",))
        check("sandbox: may not take a gift", chief.command("wpgift anvil"), "RESULT", absent=("RESULT 100",))
        check("sandbox: may ask", chief.command("wptier anvil"), "RESULT Neutral;")
        check("unknown faction", bob.command("fpadj nobody 5"), "refused: no faction")
        check("bad id", bob.command("fpadj ../secure/world 5"), "refused: no faction")

        # ---- 8. quests, restart
        set_to(bob, "anvil", 100), set_to(bob, "riders", 0), set_to(bob, "millers", 0)
        bob.command("fpquest fc-errand")
        check("quest: paid", t.quiet(bob, 1.5) + bob.command("fpat anvil"), "RESULT 300;")
        bob.command("fpquest fc-quiet"), t.quiet(bob, 1.5)
        is_("quest: two factions, no spillover", (points(bob, "anvil"), points(bob, "millers"), points(bob, "riders")), (360, 70, 20))
        bob.command("talk stranger")
        check("hidden: met, it is listed", bob.command("standing"), "The Veiled Hand")
        check("hidden: the clerk still does not write it down", bob.command("ask clerk about standing"), "The Company: 360", absent=("Hand",))
        bob.command("quit"), ann.command("quit")
        time.sleep(1)
        g.stop()
        with open(g.ledger()) as f:
            data = json.load(f)
        data["paid"]["bob"] = [p for p in data["paid"]["bob"] if p != "fc-errand"]  # as if finished before the world paid for it
        for k, v in data["counters"].items():
            start, n = v.split()
            data["counters"][k] = f"{int(start) - 90000} {n}"
        with open(g.ledger(), "w") as f:
            json.dump(data, f)
        g.boot()
        bob, ann = g.enter("bob"), g.enter("ann")
        chief = g.enter("chief", True)
        for name in ("ann", "bob"):
            chief.command("goto /domains/town/square")
            chief.command(f"clone {D}fp")
            chief.command("give fp to " + name)
        for c in (ann, bob):
            c.command("fpgo " + D + "hall")
        is_("restart: kept, and an old quest is paid at login", (points(bob, "anvil"), points(bob, "millers")), (560, 30))
        check("restart: the hidden one is still known", bob.command("standing"), "The Veiled Hand")
        is_("next day: a repeat is whole again", t.number(r"ok \+(\d+)", ann.command("fpadj weavers 20 job.x")), 20)
        check("next day: gifts are taken again", ann.command("donate 10 gold to rider"), "You give Rider 10 gold")
    finally:
        try:
            g.stop()
        except (OSError, ValueError):
            pass
        if h.failures:
            print("kept:", g.work)
        else:
            shutil.rmtree(g.work, ignore_errors=True)
    print(f"\n{len(h.failures)} failure(s)" if h.failures else "\nall faction checks passed")
    sys.exit(1 if h.failures else 0)


if __name__ == "__main__":
    main()
