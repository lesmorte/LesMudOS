#!/usr/bin/env python3
"""Tests for perishable items (SpoilSeconds on /std/item), the meat item (/std/meat) and the beast table's new columns.

  1. A perishable item writes its time when it is made, reads "fresh / a few minutes left / turning / spoiled" in look, spoils at its time
     with one line to whoever holds it, is then named "a spoiled ...", worth nothing, refused by eat and drink, and rots away later.
  2. Restored after its time (a save record), it is spoiled at once and nobody is told; a saved time later than a fresh one is cut back.
  3. Stacks: two stacks of different ages merge, and the merged stack takes the earlier time; split halves share it; a spoiled stack and a
     fresh one never merge.
  4. An item that never spoils has no time, no property and no call-out of its own.
  5. The meat item: named from the beast table's meat column ("a piece of hare meat"), a material in the "meat" category, perishable for
     half an hour, refused raw ("cook it first"), "spoiled hare meat" when spoiled; a beast with no pieces gives a scrap. The table's part
     word: "a hare pelt" that still answers to "skin". QueryBeast has the three new columns.

Usage (after `dotnet build`):   LESMUDOS_TEST_PORT=5091 python3 tests/perishable_test.py
"""
import os
import re
import shutil
import sys
import tempfile
import time

os.environ.setdefault("LESMUDOS_TEST_PORT", "5091")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as a  # noqa: E402

T = "/domains/pt/"
check = h.check

PROBE = r'''// @inherit /std/thing
public class PtProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("pmake", Do); AddAction("prestore", Do); AddAction("pq", Do); AddAction("pcall", Do); }
    private object? Arg(string a)
    {
        if (a == "_") return "";
        if (int.TryParse(a, out var n)) return n;
        return a;
    }
    private static string Show(object? r) => r is List<string> l ? "[" + string.Join(",", l) + "]" : r?.ToString() ?? "null";
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        try
        {
            switch (QueryVerb())
            {
                case "pmake":
                {
                    var ob = CloneObject(w[0]);
                    if (w.Length > 1) ob.Call<bool>("SetQuantity", int.Parse(w[1]));
                    MoveObject(ob, me);
                    var held = ob.Call<ObjectRef>("Settle") ?? ob;
                    Write("MADE " + held.Call<string>("Short") + "\n");
                    return true;
                }
                case "prestore":
                {
                    var ob = CloneObject(w[0]);
                    var ok = ob.Call<bool>("RestoreState", w[1].Replace("NOW", Time().ToString()).Replace("PAST", (Time() - 100).ToString()).Replace("FAR", (Time() + 99999).ToString()));
                    MoveObject(ob, me);
                    Write("RESTORED " + ok + " " + ob.Call<string>("Short") + "\n");
                    return true;
                }
                case "pq":
                {
                    var ob = Present(w[0].Replace('_', ' '), me);
                    if (ob == null) { Write("PQ none\n"); return true; }
                    var r = ob.Call(w[1], w.Skip(2).Select(Arg).ToArray());
                    if (w[1] == "QuerySpoilsAt") { var at = ob.Call<long>("QuerySpoilsAt"); r = (at == 0 ? 0 : at - Time()).ToString(); } // seconds from now; 0 for never
                    Write("PQ " + Show(r) + "\n");
                    return true;
                }
                case "pcall":
                {
                    var r = LoadObject(w[0]).Call(w[1], w.Skip(2).Select(Arg).ToArray());
                    Write("PCALL " + Show(r) + "\n");
                    return true;
                }
            }
        }
        catch (MudRuntimeException e) { Write("PERR " + e.Message + "\n"); }
        return true;
    }
}
'''

BUN = r'''// @inherit /std/consumable
public class PtBun : Consumable
{
    public override void Create()
    {
        Name = "bun"; Ids.Add("bun"); ShortDesc = "a bun"; LongDesc = "A soft bun."; Value = 4; HealAmount = 1; UseVerb = "eat";
        Stackable = true; SpoilSeconds = 6; SpoiledAfterSeconds = 5;
    }
}
'''

LOAF = r'''// @inherit /std/item
public class PtLoaf : Item
{
    public override void Create()
    {
        Name = "loaf"; Ids.Add("loaf"); ShortDesc = "a loaf"; LongDesc = "A long loaf."; Value = 3; Stackable = true; Plural = "loaves"; SpoilSeconds = 3000;
    }
}
'''

STONE = r'''// @inherit /std/item
public class PtStone : Item
{
    public override void Create() { Name = "stone"; Ids.Add("stone"); ShortDesc = "a stone"; LongDesc = "A grey stone."; Value = 1; Stackable = true; }
}
'''

BEASTS = r'''// @inherit /std/craft_data
public class PtBeasts : CraftData
{
    public override void Create()
    {
        Proficiency("butchery", "Butchery", "gathering", "Cutting meat.");
        Gather("butcher", "butchery", "meat cleaver");
        Beast("hare", "Hare", 3, 2, 1, meat: 2, pieces: 1, part: "pelt");
        Beast("newt", "Newt", 1, 1, 1);
    }
}
'''


def pq(c, what, method, *args):
    out = c.command(f"pq {what} {method} " + " ".join(args))
    m = re.search(r"PQ (.*)", out)
    return m.group(1).strip() if m else out


def pcall(c, path, method, *args):
    out = c.command(f"pcall {path} {method} " + " ".join(args))
    m = re.search(r"PCALL (.*)", out)
    return m.group(1).strip() if m else out


def run():
    w = h.Client("ptwiz")
    w.read_until("> ")
    check("the secret makes the first wizard", w.command("promote " + h.SECRET), "level 10 wizard")
    a.drain(w, 0.4)
    w.command("down")
    a.drain(w, 0.4)

    print("\n=== a perishable item")
    check("a bun is made", w.command(f"pmake {T}bun"), "MADE a bun")
    left = int(pq(w, "bun", "QuerySpoilsAt") or -1)
    check("it writes its time when it is made (6 seconds from now)", str(left in (5, 6)), "True")
    check("it is perishable", pq(w, "bun", "QueryPerishable"), "True")
    check("look says how fresh it is (under a quarter hour left)", w.command("look at bun"), "It has a few minutes left.")
    check("its value is its own while fresh", pq(w, "bun", "QueryValue"), "4")
    check("its state is saved with the time", pq(w, "bun", "QueryState"), "p.spoils=")
    seen = a.quiet(w, 7.5)
    check("it spoils at its time, and the holder is told once", seen, "Your bun has spoiled.")
    check("only once", str(seen.count("has spoiled")), "1")
    check("then it is named a spoiled bun", w.command("i"), "a spoiled bun")
    check("it answers to 'spoiled bun'", pq(w, "spoiled_bun", "QuerySpoiled"), "True")
    check("look says so", w.command("look at bun"), "It has spoiled.")
    check("worth nothing", pq(w, "bun", "QueryValue"), "0")
    check("eat refuses it", w.command("eat bun"), "A spoiled bun has spoiled. You would not eat it now.")
    check("freshness reads spoiled", pq(w, "bun", "QueryFreshness"), "spoiled")
    seen = a.quiet(w, 6.0)
    check("it rots away SpoiledAfterSeconds later, with a line", seen, "Your spoiled bun rots away to nothing.")
    check("and is gone", w.command("i"), "", absent=("bun",))

    print("\n=== restored")
    out = w.command(f"prestore {T}bun p.spoils=PAST")
    check("restored after its time: spoiled at once", out, "RESTORED True a spoiled bun")
    seen = a.quiet(w, 1.5)
    check("and nobody is told (it happened while it was put away)", seen, "", absent=("has spoiled",))
    w.command("drop bun")
    a.drain(w, 0.3)
    w.command(f"prestore {T}loaf p.spoils=FAR")
    left = int(pq(w, "loaf", "QuerySpoilsAt") or -1)
    check("a saved time later than a fresh one is cut back to the fresh one (3000 s)", str(2995 <= left <= 3000), "True")
    pq(w, "loaf", "Vanish")
    a.drain(w, 0.3)

    print("\n=== stacks")
    w.command(f"pmake {T}loaf 2")
    time.sleep(2.2)
    out = w.command(f"pmake {T}loaf 3")
    check("two stacks of different ages merge into one", out, "MADE 5 loaves")
    left = int(pq(w, "loaf", "QuerySpoilsAt") or -1)
    check("the merged stack takes the earlier time (the older one's)", str(2995 <= left <= 2998), "True")
    w.command("drop 2 loaves")
    a.drain(w, 0.3)
    w.command("get 2 loaves")
    a.drain(w, 0.3)
    left2 = int(pq(w, "loaf", "QuerySpoilsAt") or -1)
    check("split halves keep the same time, and merge back", str(left2 == left or abs(left2 - left) <= 1) + " " + pq(w, "loaf", "QueryQuantity"), "True 5")
    w.command(f"prestore {T}loaf p.spoils=PAST")
    out = w.command("i")
    check("a spoiled stack and a fresh one never merge", out, "a spoiled loaf", "a loaf (x5)")
    w.command("drop all loaves")
    a.drain(w, 0.3)

    print("\n=== never spoils")
    w.command(f"pmake {T}stone")
    check("a stone is not perishable", pq(w, "stone", "QueryPerishable"), "False")
    check("it has no time", "[" + pq(w, "stone", "QuerySpoilsAt") + "]", "[0]")
    check("nor a property", pq(w, "stone", "QueryState"), "", absent=("spoils",))
    check("look says nothing of freshness", w.command("look at stone"), "A grey stone.", absent=("fresh", "spoiled"))
    check("SpoilNow does nothing to it", pq(w, "stone", "SpoilNow"), "False")
    w.command("drop stone")

    print("\n=== meat and the beast table")
    beast = pcall(w, "/secure/crafting", "QueryBeast", "hare")
    check("QueryBeast has the meat value, the pieces and the skin's word", beast, "[Hare,3,2,1,0,2,1,pelt]")
    check("a beast with none has 0, 0 and 'skin'", pcall(w, "/secure/crafting", "QueryBeast", "newt"), "[Newt,1,1,1,0,0,0,skin]")
    ids = pcall(w, "/secure/crafting", "QueryMaterialIds")
    check("the meat is a material; a beast with no pieces has none", ids, "hare_meat", absent=("newt_meat",))
    out = w.command("pmake /std/meat?p.kind=hare")
    if "PERR" in out:
        out = w.command("prestore /std/meat p.kind=hare")
    check("meat of a hare is a piece of hare meat", out, "a piece of hare meat")
    check("it is perishable for half an hour", pq(w, "meat", "QuerySpoilsAt"), "1800")
    check("worth the table's meat value", pq(w, "meat", "QueryValue"), "2")
    check("look: fresh, and used in crafting", w.command("look at meat"), "raw hare meat", "It is fresh.", "It is used in crafting.")
    check("raw meat cannot be eaten", w.command("eat meat"), "You would rather cook it first.")
    check("a trusted caller can spoil it now (the wizard's test hook)", pq(w, "meat", "SpoilNow"), "True")
    check("spoiled meat is spoiled hare meat", w.command("i"), "spoiled hare meat")
    check("and refused as spoiled", w.command("eat meat"), "has spoiled. You would not eat it now.")
    w.command("drop meat")
    a.drain(w, 0.3)
    out = w.command("prestore /std/meat p.kind=newt")
    check("a beast with no pieces makes a worthless scrap", out, "a scrap of meat")
    w.command("drop meat")
    out = w.command("prestore /std/skin p.kind=hare")
    check("the table's part word names the skin: a hare pelt", out, "a hare pelt")
    check("it still answers to 'skin' and 'hare skin'", pq(w, "hare_skin", "QueryName"), "Hare Pelt")
    check("and to 'pelt'", pq(w, "pelt", "QueryValue"), "3")
    check("help butcher names the table's tool", w.command("help butcher"), "butcher [CORPSE]", "a meat cleaver")
    return w


def main():
    work = tempfile.mkdtemp(prefix="lesmudos-perish-")
    mudlib = os.path.join(work, "mudlib")
    h.copy_mudlib(mudlib)
    h.use_town(mudlib)
    os.makedirs(os.path.join(mudlib, "domains", "pt"), exist_ok=True)
    os.makedirs(os.path.join(mudlib, "crafting"), exist_ok=True)
    for name, src in (("probe", PROBE), ("bun", BUN), ("loaf", LOAF), ("stone", STONE)):
        h.write(mudlib, T + name, src)
    h.write(mudlib, "/crafting/pt_beasts", BEASTS)
    init = a.HALL_INIT.replace("/domains/ranktest/probe", T + "probe")
    h.write(mudlib, T + "hall", a.room("PtHall", "The Pantry", {"out": h.TOWN_SQUARE}, reset=3000).replace("    }\n}\n", "    }\n" + init + "}\n", 1))
    h.edit(mudlib, h.TOWN_SQUARE, 'Exits["north"]', f'Exits["down"] = "{T}hall";\n        Exits["north"]')
    proc, log = a.start_driver(work, mudlib)
    started = time.time()
    try:
        w = run()
        w.command("shutdown")
        time.sleep(1.5)
        log.flush()
        logged = open(os.path.join(work, "driver.log")).read()
        check("the driver logged no errors", "ok" if "ERROR" not in logged else logged[logged.index("ERROR"):][:800], "ok")
    finally:
        proc.kill()
        log.close()
        if h.failures:
            print("\n--- driver log ---")
            print(open(os.path.join(work, "driver.log")).read()[-3000:])
        shutil.rmtree(work, ignore_errors=True)
    print(f"\nwhole test {time.time() - started:.0f} s")
    print(f"{len(h.failures)} failure(s)")
    return 1 if h.failures else 0


if __name__ == "__main__":
    sys.exit(main())
