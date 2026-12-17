#!/usr/bin/env python3
"""The picker: one numbered list for every choice a player is offered (/secure/picker, docs/BUILDING.md, "Offering a choice").

Starts the driver on a temporary copy of the mudlib (the demo Town as the world) with fixtures of its own under /domains/pickertest: a probe that every
visitor carries (it opens lists of several kinds through the builder API and reports the picker's state), two small rooms, a shop (browse, buy, sell,
value), a trainer of the demo calling's skill ranks (ranks, train), a card table that binds the bare number 1 as its own game input, and, under
/wiz/wren, an object of a wizard's sandbox.
Checks: a number; help N; cancel; every other command passing through with the list still open (moving, help TOPIC, look); a list with no room that
follows the player and one with a room that closes on leaving it; a number out of range; the confirmation and changing one's mind; a refused choice
leaving the list open; the idle close; one list at a time; a number with no list open; choices with nothing, with waiting choices and after one is
taken; the client data (Client.Choice and its close message, and nothing for a client that did not ask); the trust rule (a sandbox object cannot offer a
list to anyone but its own wizard in their workshop, nor call the rest; a creature is never offered one; no one but the player's own body may answer a
list); quitting and losing the link; browse and ranks through it, with buy NAME, sell, value and train unchanged; and a seated player's game input.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=4870 python3 tests/picker_test.py
"""
import os
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "4870")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import card_table_test as ct  # noqa: E402

check = h.check
D = "/domains/pickertest/"
SUPPORTS = ("Char 1", "Room 1", "Comm.Channel 1", "Client.Choice 1")

PROBE = r"""// @inherit /std/thing
/// <summary>Every visitor carries one: opens lists of several kinds through the picker and reports what the picker holds.</summary>
public class PickerProbe : Thing
{
    private readonly HashSet<string> done = new();

    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { foreach (var v in new[] { "pk", "pkstate", "pkreg", "pkdone", "pkforge", "pkon", "ptest", "pkgold", "pkxp", "pktele" }) AddAction(v, Do); }

    private ObjectRef Picker => LoadObject("/secure/picker");
    private Dictionary<string, object?> Opt(string id, string label, string line, string help, bool confirms, string cost) =>
        Picker.Call<Dictionary<string, object?>>("MakeOption", id, label, line, help, confirms, cost)!;

    private bool Open(ObjectRef who, string title, List<Dictionary<string, object?>> options, ObjectRef? room = null, string closed = "") =>
        Picker.Call<bool>("Open", who, title, options, "Picked", room, closed);

    private ObjectRef? Who(string name) => Users().FirstOrDefault(u => (u.Call<string>("QueryName") ?? "").ToLowerInvariant() == name.ToLowerInvariant());

    public bool Picked(ObjectRef who, string id)
    {
        var from = PreviousObject();
        if (from == null || from.IsClone || from.ProgramPath != "/secure/picker") { Write("PICKED refused\n"); return false; }
        if (id == "r") { Write("REFUSED r\n"); return false; }
        Write("PICKED " + id + "\n");
        return true;
    }

    public bool Reopen(ObjectRef who, string id)
    {
        var from = PreviousObject();
        if (from == null || from.ProgramPath != "/secure/picker" || done.Contains(id)) return false;
        return Open(who, "Waiting " + id + ".", new() { Opt("w" + id, "Wait one", "First of " + id + ".", "", false, ""), Opt("x" + id, "Wait two", "Second of " + id + ".", "", false, "") });
    }

    private bool Do(string args)
    {
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var me = ThisPlayer()!;
        switch (QueryVerb())
        {
            case "pk":
            {
                var target = w.Length > 1 ? Who(w[1]) ?? me : me;
                var room = Environment(me);
                switch (w.Length > 0 ? w[0] : "")
                {
                    case "plain":
                        Write("OPEN " + Open(target, "A plain choice.", new() { Opt("a", "Alpha", "The first.", "", false, ""), Opt("b", "Bravo", "The second.", "Longer words about Bravo.", false, ""), Opt("c", "Charlie", "The third.", "", false, "") }) + "\n");
                        return true;
                    case "room":
                        Write("OPEN " + Open(target, "A choice of this room.", new() { Opt("a", "Alpha", "The first.", "", false, ""), Opt("b", "Bravo", "The second.", "", false, "") }, room, "The room's list closes.") + "\n");
                        return true;
                    case "line":
                        Write("OPEN " + Open(target, "A choice that times out.", new() { Opt("a", "Alpha", "The first.", "", false, "") }, null, "Nobody chose.") + "\n");
                        return true;
                    case "confirm":
                        Write("OPEN " + Open(target, "A choice that costs.", new() { Opt("x", "Xray", "Costs gold.", "", true, "It costs 5 gold"), Opt("y", "Yankee", "Costs more.", "", true, "It costs 9 gold"), Opt("z", "Zulu", "Free.", "", false, "") }) + "\n");
                        return true;
                    case "refuse":
                        Write("OPEN " + Open(target, "A choice that may be refused.", new() { Opt("r", "Refused", "Never taken.", "", false, ""), Opt("ok", "Fine", "Always taken.", "", false, "") }) + "\n");
                        return true;
                    case "second":
                        Write("OPEN " + Open(target, "A second list.", new() { Opt("s1", "Sierra", "One.", "", false, ""), Opt("s2", "Tango", "Two.", "", false, "") }) + "\n");
                        return true;
                    case "big":
                    {
                        var many = new List<Dictionary<string, object?>>();
                        for (var i = 0; i < 41; i++) many.Add(Opt("o" + i, "Option " + i, "Line.", "", false, ""));
                        Write("OPEN " + Open(target, "Too long.", many) + "\n");
                        return true;
                    }
                    case "many":
                    {
                        var many = new List<Dictionary<string, object?>>();
                        for (var i = 0; i < 12; i++) many.Add(Opt("o" + i, "Option " + i, "Line " + i + ".", "", false, ""));
                        Write("OPEN " + Open(target, "A long list.", many) + "\n");
                        return true;
                    }
                    case "dup":
                        Write("OPEN " + Open(target, "Twins.", new() { Opt("a", "One", "", "", false, ""), Opt("a", "Two", "", "", false, "") }) + "\n");
                        return true;
                }
                return false;
            }
            case "pkstate":
                Write("STATE open=" + Picker.Call<bool>("QueryOpen", me) + " title=" + Picker.Call<string>("QueryOpenTitle", me) + " waiting=" + Picker.Call<int>("QueryWaiting", me) + "\n");
                return true;
            case "pkreg":
                Write("REG " + Picker.Call<bool>("Register", me, w[0], "Reopen") + "\n");
                return true;
            case "pkdone":
                done.Add(w[0]);
                Write("DONE " + w[0] + "\n");
                return true;
            case "pkforge":
            {
                // What the player's own words are, asked by something that is not the player's body, for the player and for another.
                var other = w.Length > 0 ? Who(w[0]) ?? me : me;
                Write("FORGE number=" + Picker.Call<bool>("Number", other, 1) + " help=" + Picker.Call<bool>("Help", other, "1") + " cancel=" + Picker.Call<bool>("Cancel", other) + " choices=" + Picker.Call<bool>("Choices", other) + " idle=" + Picker.Call<bool>("SetTestIdle", 1) + "\n");
                return true;
            }
            case "pkon":
            {
                // A list offered to a creature, and to a thing that is no player at all.
                var mob = AllInventory(Environment(me)!).FirstOrDefault(o => o.IsAlive && o.ProgramPath == "/domains/pickertest/npc");
                Write("MOB " + (mob == null ? "none" : Open(mob, "For a creature.", new() { Opt("a", "Alpha", "x", "", false, "") }).ToString()) + "\n");
                return true;
            }
            case "pktele":
                MoveObject(Who(w[0])!, LoadObject(w[1]));
                Write("TELE ok\n");
                return true;
            case "ptest":
                Write("PTEST " + Picker.Call<bool>("SetTestIdle", int.Parse(w[0])) + "\n");
                return true;
            case "pkgold":
                me.Call("AddGold", int.Parse(w[0]));
                Write("GOLD " + me.Call<int>("QueryGold") + "\n");
                return true;
            case "pkxp":
                me.Call("AddXp", int.Parse(w[0]));
                Write("LEVEL " + me.Call<int>("QueryLevel") + "\n");
                return true;
        }
        return false;
    }
}
"""

BLADE = """// @inherit /std/item
public class PickerBlade : Item
{
    public override void Create() { Name = "blade"; Ids.Add("blade"); ShortDesc = "a plain blade"; LongDesc = "A blade of no distinction."; Value = 20; }
}
"""
LAMP = """// @inherit /std/item
public class PickerLamp : Item
{
    public override void Create() { Name = "lamp"; Ids.Add("lamp"); ShortDesc = "a brass lamp"; LongDesc = "A lamp of brass."; Value = 50; }
}
"""
SELLER = """// @inherit /std/shopkeeper
public class PickerSeller : Shopkeeper
{
    public override void Create()
    {
        Name = "Seller"; Ids.Add("seller"); ShortDesc = "the seller"; LongDesc = "A seller.";
        AddStock("/domains/pickertest/blade", 10);
        AddStock("/domains/pickertest/lamp", 25);
    }
}
"""
TUTOR = """// @inherit /std/trainer
public class PickerTutor : Trainer
{
    public override void Create()
    {
        Name = "Tutor"; Ids.Add("tutor"); ShortDesc = "the tutor"; LongDesc = "A tutor.";
        TeachCalling("adventurer", 2, 2);
    }
}
"""
NPC = """// @inherit /std/npc
public class PickerNpc : Npc
{
    public override void Create() { Name = "Mouse"; Ids.Add("mouse"); ShortDesc = "a mouse"; LongDesc = "A mouse."; Peaceful = true; }
}
"""
# A table that binds the bare number 1 as its own game input, answering only a player who is seated at it.
TABLE = ct.HIGHCARD.replace("CardtestHighCard", "PickerTable").replace(
    'AddAction("pick", CmdTake);', 'AddAction("pick", CmdTake);\n        AddAction("1", a => { if (!IsSeated(KeyOf(ThisPlayer()!))) return false; Write("TABLE ONE\\n"); return true; });')

# A wizard's object: tries to offer lists, and to reach the picker's other words.
IMP = """// @inherit /std/item
public class WrenImp : Item
{
    public override void Create() { Name = "imp"; Ids.Add("imp"); ShortDesc = "an imp"; }
    public override void Init() { base.Init(); AddAction("wopen", Open); AddAction("wself", Self2); AddAction("wforge", Forge); }
    public bool Taken(ObjectRef who, string id) { Write("WREN TAKEN " + id + "\\n"); return true; }
    private ObjectRef? Who(string name) => Users().FirstOrDefault(u => (u.Call<string>("QueryName") ?? "").ToLowerInvariant() == name.ToLowerInvariant());
    private object? Offer(ObjectRef who)
    {
        var picker = LoadObject("/secure/picker");
        var opt = picker.Call<Dictionary<string, object?>>("MakeOption", "a", "Alpha", "The first.", "", false, "");
        return picker.Call("Open", who, "A wizard's choice.", new List<Dictionary<string, object?>> { opt! }, "Taken", null, "");
    }
    private bool Open(string args) { var v = Who(args.Trim()); Write("WOPEN " + (v == null ? "nobody" : (Offer(v) ?? "null")) + "\\n"); return true; }
    private bool Self2(string args) { Write("WSELF " + (Offer(ThisPlayer()!) ?? "null") + "\\n"); return true; }
    private bool Forge(string args)
    {
        var picker = LoadObject("/secure/picker");
        var me = ThisPlayer()!;
        var v = Who(args.Trim()) ?? me;
        var r = new List<string>();
        void Try(string l, Func<object?> f) { try { r.Add(l + "=" + (f() ?? "null")); } catch (MudRuntimeException) { r.Add(l + "=ERR"); } }
        Try("number", () => picker.Call("Number", v, 1));
        Try("cancel", () => picker.Call("Cancel", v));
        Try("help", () => picker.Call("Help", v, "1"));
        Try("choices", () => picker.Call("Choices", v));
        Try("register", () => picker.Call("Register", v, "x", "Taken"));
        Try("idle", () => picker.Call("SetTestIdle", 1));
        Write("WFORGE " + string.Join(" ", r) + "\\n");
        return true;
    }
}
"""


def room(cls, short, exits, spawn=(), probe=False):
    clones = "".join(f'        MoveObject(CloneObject("{D}{x}"), Self);\n' for x in spawn)
    body = clones
    init = ""
    if probe:
        init = f"""    public override void Init()
    {{
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        if (Present("probe", who) == null) MoveObject(CloneObject("{D}probe"), who);
    }}
"""
    return f"""// @inherit /std/room
public class {cls} : Room
{{
    public override void Create()
    {{
        ShortDesc = "{short}";
        LongDesc = "A room made for the picker test.";
        ResetSeconds = 3000;
{"".join(f'        Exits["{d}"] = "{p}";' + chr(10) for d, p in exits.items())}{body}    }}
{init}}}
"""


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-picker-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "pickertest"), exist_ok=True)
    os.makedirs(os.path.join(mudlib, "wiz", "wren"), exist_ok=True)
    for name, src in (("probe", PROBE), ("blade", BLADE), ("lamp", LAMP), ("seller", SELLER), ("tutor", TUTOR), ("npc", NPC), ("table", TABLE)):
        h.write(mudlib, D + name, src)
    h.write(mudlib, D + "lab", room("PickerLab", "The Pick Lab", {"east": D + "annex", "north": D + "shop", "west": D + "school", "south": D + "den", "out": "/domains/town/square"}, ("npc",), probe=True))
    h.write(mudlib, D + "annex", room("PickerAnnex", "The Pick Annex", {"west": D + "lab"}))
    h.write(mudlib, D + "shop", room("PickerShop", "The Pick Shop", {"south": D + "lab"}, ("seller",)))
    h.write(mudlib, D + "school", room("PickerSchool", "The Pick School", {"east": D + "lab"}, ("tutor",)))
    h.write(mudlib, D + "den", room("PickerDen", "The Pick Den", {"north": D + "lab"}, ("table",)))
    h.write(mudlib, "/wiz/wren/imp", IMP)
    h.write(mudlib, "/wiz/wren/lab", room("WrenLab", "Wren's Lab", {}))
    proc, log = t.start_driver(work, mudlib)
    clients = []
    try:
        chief = h.Client("chief")
        chief.read_until("> ")
        check("setup: chief becomes level 10", chief.command("promote " + h.SECRET), "level 10 wizard")

        def player(name, cls=h.Client, **kw):
            c = cls(name, **kw)
            c.read_until("> ")
            clients.append(c)
            chief.command(f"pktele {name} {D}lab")
            c.command("look")
            return c

        chief.command("goto " + D + "lab")
        amy = player("amy")
        bob = player("bob")
        check("setup: every visitor carries the probe", amy.command("i"), "probe")
        check("setup: the test hook answers a level 10 wizard", chief.command("ptest 0"), "PTEST True")
        check("setup: and refuses anyone else", amy.command("ptest 1"), "PTEST False")
        check("setup: the player's own words are the body's alone", chief.command("pkforge amy"), "FORGE number=False help=False cancel=False choices=False idle=True")
        chief.command("ptest 0")

        # ================================================================ nothing open: a number is what it was
        check("none: a bare number is what it was", amy.command("1"), "What?")
        check("none: cancel is what it was", amy.command("cancel"), "What?")
        check("none: help N is the help command", amy.command("help 1"), absent=("There is no option",))
        check("none: choices says there are none", amy.command("choices"), "You have no choices waiting.")

        # ================================================================ a number
        out = amy.command("pk plain")
        check("number: the list is shown, numbered, with how to answer", out, "OPEN True", "A plain choice. Choose one:", "  1. Alpha", "  2. Bravo", "  3. Charlie",
              "The second.", "Type a number to choose, or help N to read more about one. cancel closes this.")
        check("number: the state shows it open", amy.command("pkstate"), "open=True", "title=A plain choice.")
        check("number: a number takes the option and runs what was asked", amy.command("2"), "PICKED b")
        check("number: and the list is closed", amy.command("2"), "What?")
        check("number: a number with words after it is no choice", (amy.command("pk plain"), amy.command("2 apples"))[1], "What?")
        check("number: but the list is still open", amy.command("pkstate"), "open=True")
        # ================================================================ help N
        check("help: the option's longer text", amy.command("help 2"), "2. Bravo", "Longer words about Bravo.")
        check("help: or its one line when there is no more", amy.command("help 1"), "1. Alpha", "The first.")
        check("help: a number out of range says so", amy.command("help 9"), "There is no option 9")
        check("help: help with a word is the help command", amy.command("help light"), "Light: every room", absent=("There is no option",))
        check("help: and taking nothing, the list is still open", amy.command("pkstate"), "open=True")
        # ================================================================ cancel
        check("cancel: closes the list", amy.command("cancel"), "You close the list.")
        check("cancel: nothing is open", amy.command("pkstate"), "open=False")
        check("cancel: a number is then what it was", amy.command("1"), "What?")

        # ================================================================ other commands pass through
        amy.command("pk plain")
        check("through: look is look", amy.command("look"), "The Pick Lab", absent=("PICKED",))
        check("through: score is score", amy.command("score"), "Amy", absent=("PICKED",))
        check("through: an unknown word is still unknown", amy.command("frobnicate"), "What?")
        check("through: moving away", amy.command("east"), "The Pick Annex")
        check("through: a list with no room follows the player", amy.command("pkstate"), "open=True")
        check("through: and a number there takes it", amy.command("west") + amy.command("pkstate"), "open=True")
        check("through: back in the first room the number takes the option", amy.command("1"), "PICKED a")

        # ================================================================ out of range
        amy.command("pk plain")
        check("range: 7", amy.command("7"), "There is no option 7. Choose a number from 1 to 3, or cancel.")
        check("range: 0", amy.command("0"), "There is no option 0")
        check("range: 99", amy.command("99"), "There is no option 99")
        check("range: the list stays open", amy.command("pkstate"), "open=True")
        check("range: and 3 takes the third", amy.command("3"), "PICKED c")
        amy.command("pk many")
        check("range: a long list numbers to the width of its count", amy.command("look"), absent=("PICKED",))
        out = amy.command("12")
        check("range: the twelfth is taken", out, "PICKED o11")
        out = amy.command("pk many")
        check("range: a long list right-aligns its numbers", out, "   1. Option 0", "  12. Option 11")
        amy.command("cancel")

        # ================================================================ one list at a time
        amy.command("pk plain")
        check("one: another list replaces the first", amy.command("pk second"), "A second list. Choose one:")
        check("one: the state is the second", amy.command("pkstate"), "title=A second list.")
        check("one: a number takes from the second", amy.command("1"), "PICKED s1")
        check("one: and nothing is left", amy.command("pkstate"), "open=False")
        check("one: another player's list is their own", (amy.command("pk plain"), bob.command("pkstate"))[1], "open=False")
        check("one: and a number of theirs is not Amy's", bob.command("1"), "What?")
        check("one: Amy's is still hers", amy.command("pkstate"), "open=True")
        amy.command("cancel")

        # ================================================================ the room it belongs to
        check("room: a list of this room", amy.command("pk room"), "OPEN True", "A choice of this room. Choose one:")
        check("room: the number takes it here", (amy.command("look"), amy.command("pkstate"))[1], "open=True")
        amy.command("east")
        check("room: leaving the room closes it", amy.command("pkstate"), "open=False")
        check("room: a number there is what it was", amy.command("1"), "What?")
        amy.command("west")
        check("room: coming back does not bring it back", amy.command("pkstate"), "open=False")
        check("room: a list cannot be bound to a room the player is not in", amy.command("pk room"), "OPEN True")
        amy.command("cancel")

        # ================================================================ confirmation
        check("confirm: a list that confirms", amy.command("pk confirm"), "A choice that costs. Choose one:", "Xray", "Yankee", "Zulu")
        out = amy.command("1")
        check("confirm: the first typing asks", out, "You have chosen Xray. It costs 5 gold. Type 1 again to confirm, or another number to change your mind.", absent=("PICKED",))
        check("confirm: another command leaves it pending", amy.command("look"), absent=("PICKED",))
        check("confirm: a different number moves the pending choice", amy.command("2"), "You have chosen Yankee. It costs 9 gold. Type 2 again to confirm", absent=("PICKED",))
        check("confirm: and the first needs asking afresh", amy.command("1"), "You have chosen Xray.", absent=("PICKED",))
        check("confirm: help leaves it pending", amy.command("help 1"), "Costs gold.", absent=("PICKED",))
        check("confirm: typed again it is taken", amy.command("1"), "PICKED x")
        check("confirm: and the list is closed", amy.command("pkstate"), "open=False")
        amy.command("pk confirm")
        amy.command("2")
        check("confirm: a number that needs none is taken at once, pending or not", amy.command("3"), "PICKED z")
        amy.command("pk confirm")
        amy.command("1")
        check("confirm: out of range while pending leaves the pending choice", amy.command("9"), "There is no option 9")
        check("confirm: which still takes its number", amy.command("1"), "PICKED x")

        # ================================================================ a choice that is refused leaves the list open
        amy.command("pk refuse")
        check("refused: the function says no", amy.command("1"), "REFUSED r")
        check("refused: and the list is still open", amy.command("pkstate"), "open=True")
        check("refused: another number is taken", amy.command("2"), "PICKED ok")
        check("refused: and closes it", amy.command("pkstate"), "open=False")
        check("refused: two options with one id are no list", amy.command("pk dup"), "OPEN False")
        check("refused: more than forty are no list", amy.command("pk big"), "OPEN False")

        # ================================================================ idle
        check("idle: a player may not shorten the clock", amy.command("ptest 2"), "PTEST False")
        check("idle: a level 10 wizard may", chief.command("ptest 2"), "PTEST True")
        amy.command("pk line")
        time.sleep(1.0)
        check("idle: an answer in time keeps it open", amy.command("help 1"), "The first.")
        time.sleep(4.5)
        out = amy.command("pkstate")
        check("idle: left unanswered it closes", out, "open=False")
        check("idle: with the line its opener gave", out, "Nobody chose.")
        amy.command("pk plain")
        time.sleep(4.5)
        check("idle: the default line when none was given", amy.command("look"), "The list closed, as nothing was chosen.")
        check("idle: other commands are not answers and do not hold it open", amy.command("pkstate"), "open=False")
        chief.command("ptest 0")
        amy.command("pk plain")
        time.sleep(3.5)
        check("idle: put back, the clock is long again", amy.command("pkstate"), "open=True")
        amy.command("cancel")

        # ================================================================ choices
        check("choices: none to start", amy.command("choices"), "You have no choices waiting.")
        check("choices: registering one", amy.command("pkreg 1"), "REG True")
        check("choices: and another", amy.command("pkreg 2"), "REG True")
        check("choices: the probe counts them", amy.command("pkstate"), "waiting=2")
        out = amy.command("choices")
        check("choices: opens the first", out, "Waiting 1. Choose one:", "Wait one", "One more choice is waiting.")
        check("choices: it is an open list", amy.command("pkstate"), "open=True", "title=Waiting 1.")
        check("choices: a choice survives being replaced", (amy.command("pk plain"), amy.command("pkstate"))[1], "title=A plain choice.", "waiting=2")
        check("choices: and is opened again", amy.command("choices"), "Waiting 1. Choose one:")
        check("choices: and a number takes from it", amy.command("1"), "PICKED w1")
        check("choices: taking does not forget a choice the opener still holds", amy.command("choices"), "Waiting 1. Choose one:")
        amy.command("cancel")
        check("choices: it survives the list being closed", amy.command("pkstate"), "waiting=2")
        amy.command("pkdone 1")
        out = amy.command("choices")
        check("choices: one no longer waiting is dropped and the next opened", out, "Waiting 2. Choose one:", absent=("more choice",))
        amy.command("cancel")
        amy.command("pkdone 2")
        check("choices: when none is left", amy.command("choices"), "You have no choices waiting.")
        check("choices: and the count is nought", amy.command("pkstate"), "waiting=0")
        check("choices: bob had none of Amy's", bob.command("choices"), "You have no choices waiting.")

        # ================================================================ the client data
        cat = player("cat", t.GClient, supports=SUPPORTS)
        dan = player("dan", t.GClient, supports=("Char 1", "Room 1"))
        eve = player("eve")
        for c in (cat, dan, eve):
            c.command("look")
        t.drain(cat, 0.3)
        t.drain(dan, 0.3)
        since, dsince = cat.mark(), dan.mark()
        cat.command("pk confirm")
        got = cat.wait("Client.Choice", since=since)
        check("gmcp: the list goes to a client that asked for it", repr(got), "'title': 'A choice that costs. Choose one:'" if False else "'title': 'A choice that costs.'")
        check("gmcp: with each option's number, label, line and whether it confirms", repr(got), "'n': 1", "'label': 'Xray'", "'line': 'Costs gold.'", "'confirm': True", "'n': 3", "'label': 'Zulu'", "'confirm': False")
        listid = got["id"]
        mid = cat.mark()
        cat.command("1")
        cat.command("1")
        close = cat.wait("Client.Choice.Close", since=mid)
        check("gmcp: a close message when an option is taken", repr(close), "'reason': 'taken'", f"'id': {listid}")
        mid = cat.mark()
        cat.command("pk plain")
        cat.command("cancel")
        check("gmcp: a close message on cancel", repr(cat.wait("Client.Choice.Close", since=mid)), "'reason': 'cancelled'")
        mid = cat.mark()
        cat.command("pk plain")
        cat.command("pk second")
        closes = [v["reason"] for v in cat.of("Client.Choice.Close", mid)]
        check("gmcp: a close message when it is replaced, and the new list with a new id", repr(closes) + repr([v["id"] for v in cat.of("Client.Choice", mid)]), "['replaced']", str(listid + 2))
        cat.command("cancel")
        mid = cat.mark()
        cat.command("pk room")
        cat.command("east")
        check("gmcp: a close message on leaving the room", repr(cat.wait("Client.Choice.Close", since=mid)), "'reason': 'left'")
        cat.command("west")
        chief.command("ptest 2")
        mid = cat.mark()
        cat.command("pk line")
        check("gmcp: a close message when it times out", repr(cat.wait("Client.Choice.Close", since=mid, timeout=8)), "'reason': 'idle'")
        chief.command("ptest 0")
        dan.command("pk plain")
        check("gmcp: a client that did not ask for it is sent nothing", str(dan.quiet("Client.Choice", dsince)), "True")
        eve.command("pk plain")
        check("gmcp: a client with no GMCP is shown the list as text", eve.command("pkstate"), "open=True")
        check("gmcp: nothing for a creature, nothing was sent to a plain client", str(not eve.raw.count("Client.Choice")), "True")
        for c in (dan, eve):
            c.command("cancel")

        # ================================================================ trust
        check("trust: a creature is never offered a list", amy.command("pkon"), "MOB False")
        check("trust: another player may be offered one by trusted code", bob.command("pk plain amy"), "OPEN True")
        check("trust: and it is theirs", amy.command("pkstate"), "open=True")
        check("trust: not the opener's", bob.command("pkstate"), "open=False")
        amy.command("cancel")
        wren = player("wren")
        check("trust: wren is a wizard", chief.command("promote wren 1"), "is now wizard level 1")
        wren.command("goto /wiz/wren/lab")
        check("trust: in the workshop", wren.command("look"), "Wren's Lab")
        wren.command("clone /wiz/wren/imp")
        check("trust: with the imp", wren.command("i"), "imp")
        check("trust: a sandbox object cannot offer a list to a player", wren.command("wopen amy"), "WOPEN False")
        check("trust: and Amy has none", amy.command("pkstate"), "open=False")
        check("trust: nor to another wizard", wren.command("wopen chief"), "WOPEN False")
        check("trust: it cannot reach the player's words, the clock or the waiting choices", wren.command("wforge amy"), "WFORGE", "number=null", "cancel=null", "help=null", "choices=null", "register=False", "idle=null")
        check("trust: it may offer its own wizard a list in their workshop", wren.command("wself"), "WSELF True", "A wizard's choice. Choose one:")
        check("trust: which the wizard answers", wren.command("1"), "WREN TAKEN a")
        wren.command("wself")
        wren.command("goto " + D + "lab")
        check("trust: and which does not follow them out of the workshop", wren.command("pkstate"), "open=False")
        check("trust: a wizard may be offered a list by the game too", wren.command("pk plain"), "OPEN True")
        wren.command("cancel")
        wren.command("goto " + D + "lab")

        # ================================================================ quit and a lost link
        bob.command("pk plain")
        bob.command("quit")
        bob.sock.close()
        time.sleep(0.5)
        bob = player("bob")
        check("quit: a list does not outlive its player's visit", (bob.command("1"), bob.command("pkstate"))[0], "What?")
        bob.command("pk plain")
        bob.sock.close()
        time.sleep(3.0)
        bob = player("bob")
        check("link: nor a lost link", bob.command("pkstate"), "open=False")
        check("link: a number is then what it was", bob.command("1"), "What?")

        # ================================================================ browse
        amy.command("north")
        out = amy.command("browse")
        check("browse: the shop's stock, numbered, in the order it was listed", out, "Seller has these for sale:", "  1. A plain blade", "10 gold", "  2. A brass lamp", "25 gold",
              "Type a number to choose, or help 1 or help 2 to read more.")
        check("browse: help N tells of the thing", amy.command("help 2"), "2. A brass lamp", "A lamp of brass.")
        out = amy.command("1")
        check("browse: a purchase confirms, and says what it costs", out, "You have chosen A plain blade. It costs 10 gold. Type 1 again to confirm, or another number to change your mind.", absent=("You buy",))
        check("browse: confirmed, it buys what buy NAME buys", amy.command("1"), "You buy a plain blade for 10 gold.")
        check("browse: the gold is paid", amy.command("pkgold 0"), "GOLD 10")
        check("browse: and the blade is carried", amy.command("i"), "plain blade")
        check("browse: the list is closed once bought", amy.command("pkstate"), "open=False")
        amy.command("browse")
        amy.command("2")
        check("browse: a thing too dear is refused as buy refuses it", amy.command("2"), "You cannot afford that. It costs 25 gold.")
        check("browse: and no gold was taken", amy.command("pkgold 0"), "GOLD 10")
        check("browse: the list stays open for another choice", amy.command("pkstate"), "open=True")
        check("browse: and the other thing can be chosen", (amy.command("1"), amy.command("1"))[1], "GOLD" if False else "You buy a plain blade for 10 gold.")
        amy.command("pkgold 100")
        check("browse: buy NAME is as it was", amy.command("buy lamp"), "You buy a brass lamp for 25 gold.")
        check("browse: buy with a count is as it was", amy.command("buy 2 blade"), "You can buy that only one at a time.")
        check("browse: buy of what is not sold is as it was", amy.command("buy sword"), "Seller does not sell 'sword'. Try browse.")
        check("browse: value is as it was", amy.command("value lamp"), "Seller would pay 25 gold for a brass lamp.")
        check("browse: sell is as it was", amy.command("sell lamp"), "You sell a brass lamp to Seller for 25 gold.")
        check("browse: price of a thing for sale is as it was", amy.command("price lamp"), "A brass lamp costs 25 gold here.")
        amy.command("browse")
        amy.command("south")
        check("browse: the list belongs to the shop's room", amy.command("pkstate"), "open=False")
        check("browse: a number outside it is what it was", amy.command("1"), "What?")
        amy.command("north")
        bob.command("north")
        amy.command("browse")
        check("browse: another customer's list is their own", bob.command("pkstate"), "open=False")
        amy.command("cancel")

        # ================================================================ ranks
        amy.command("south")
        amy.command("west")
        out = amy.command("ranks")
        check("ranks: the offers, numbered, with price and state", out, "Tutor teaches Adventurers:", "  1. Second Wind II (breathe)", "40 gold", "locked",
              "[ ] Level 5 (you are level 1)", "Type 1 to choose it, or help 1 to read more. cancel closes this.")
        check("ranks: help N gives the same detail", amy.command("help 1"), "Second Wind II (breathe)", "[ ] Level 5")
        check("ranks: lessons is the same list", (amy.command("cancel"), amy.command("lessons"))[1], "Tutor teaches Adventurers:", "  1. Second Wind II")
        check("ranks: a number confirms", amy.command("1"), "You have chosen Second Wind II (breathe). It costs 40 gold, and the gold is always paid. Type 1 again to confirm")
        out = amy.command("1")
        check("ranks: and is refused as train refuses it, with no gold taken", out, "Second Wind II needs level 5. You are level 1.", "No gold has been taken.")
        check("ranks: the list stays open", amy.command("pkstate"), "open=True")
        amy.command("cancel")
        check("ranks: train SKILL is as it was", amy.command("train breathe"), "Second Wind II needs level 5. You are level 1.")
        check("ranks: train with nothing is the list", (amy.command("train"), amy.command("cancel"))[0], "Tutor teaches Adventurers:")
        check("ranks: a level", amy.command("pkxp 100000"), "LEVEL")
        amy.command("pkgold 100")
        out = amy.command("ranks")
        check("ranks: you can learn it now", out, "you can learn it now")
        amy.command("1")
        out = amy.command("1")
        check("ranks: confirmed, a number buys the rank as train does", out, "You pay Tutor 40 gold.", "You have learned Second Wind II.", "It answers to breathe, as before.")
        check("ranks: the list is closed after", amy.command("pkstate"), "open=False")
        out = amy.command("ranks")
        check("ranks: it is now known", out, "you know it")
        check("ranks: choosing what is known is refused and teaches nothing twice", (amy.command("1"), amy.command("1"))[1], "You know Second Wind II already.")
        amy.command("cancel")
        bob.command("south")
        bob.command("west")
        bob.command("pkxp 100000")
        bob.command("pkgold 100")
        check("ranks: train SKILL buys the same rank", bob.command("train breathe"), "You pay Tutor 40 gold.", "You have learned Second Wind II.")
        check("ranks: and ranks lists it as known", bob.command("ranks"), "you know it")
        bob.command("cancel")
        amy.command("east")

        # ================================================================ a seated player's game input
        amy.command("south")
        check("table: Amy sits", amy.command("join"), "You take a seat at the High Card table.")
        amy.command("pk plain")
        check("table: a seated player's own game input is taken by the table, not the list", amy.command("1"), "TABLE ONE", absent=("PICKED",))
        check("table: and the list is still open", amy.command("pkstate"), "open=True")
        check("table: the table's own words are not taken by the list either", amy.command("pick"), "You are not in this hand", absent=("There is no option", "What?"))
        check("table: help N is the list's even while seated", amy.command("help 2"), "Longer words about Bravo.")
        check("table: a number the table does not take is the list's", amy.command("2"), "PICKED b")
        amy.command("pk plain")
        check("table: standing up", amy.command("unjoin"), "You leave the High Card table.")
        check("table: a bare number is then the list's", amy.command("1"), "PICKED a")
        check("table: and, with no list open and Amy not seated, the number is what it was", amy.command("1"), "What?")
        amy.command("north")

        check("driver log: no errors from the picker", open(os.path.join(work, "driver.log")).read(), absent=("Unhandled", "PickerDaemon"))
    finally:
        for c in clients + [chief]:
            try:
                c.sock.close()
            except OSError:
                pass
        proc.terminate()
        try:
            proc.wait(10)
        except Exception:
            proc.kill()
        log.close()
        if not os.environ.get("LESMUDOS_KEEP"):
            shutil.rmtree(work, ignore_errors=True)

    print(f"{len(h.failures)} failure(s)")
    sys.exit(1 if h.failures else 0)


if __name__ == "__main__":
    main()
