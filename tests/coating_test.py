#!/usr/bin/env python3
"""Coatings on a weapon, an item's own verb on the clock, blows gone astray, Vitality that does not come back, and recipes with an overseer
(docs/BUILDING.md, "A coating", "A verb of the item's own", the mods `misdirect` and `vitality_gain_pct`, "Crafting").

Starts the driver on a temporary copy of the mudlib with fixtures of its own.
Checks: a coated weapon tells its program of each blow that lands and of nobody else's call; the look line; a bare weapon says nothing; the coat ends when the program
clears it; an item with a verb of its own is used on the clock and only at its own asking; the poison kind reaches a creature; a creature with misdirect strikes
its friend and they are not enemies afterwards; healing halved and stopped; a beast with organs and no meat; an overseer's refusal, risk, extra units and word
of the result; a carried station; `brew`.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5860 python3 tests/coating_test.py
"""
import os
import re
import sys

os.environ.setdefault("LESMUDOS_TEST_PORT", "5860")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import testlib as t  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402

KEEPER = '''// @inherit /std/thing
public class CtKeeper : Thing
{
    public override void Create() { Name = "keeper"; }
    public override string? Short() => null;
    public static int Risk, Extra;
    public static string No = "";
    public void Set(string no, int risk, int extra) { No = no == "_" ? "" : no; Risk = risk; Extra = extra; }
    public string CoatLine(ObjectRef weapon) => "It is wet with oil: " + weapon.Call<string>("QueryProperty", "oil") + " left.";
    public void CoatedBlow(ObjectRef weapon, ObjectRef wielder, ObjectRef target, int applied)
    {
        var left = int.Parse(weapon.Call<string>("QueryProperty", "oil") ?? "0") - 1;
        TellObject(wielder, $"OILED {target.Call<string>("QueryName")} did={(applied > 0 ? "some" : "none")} left={left}\\n");
        if (target.IsAlive && !target.Call<bool>("IsDead")) target.Call("TakeDamage", 5, wielder, "poison");
        weapon.Call<bool>("SetProperty", "oil", left > 0 ? left.ToString() : "");
        if (left <= 0) weapon.Call<bool>("SetProperty", "coating", "");
    }
    public string CraftRefusal(ObjectRef who, string id, ObjectRef? station) => No;
    public double CraftRisk(ObjectRef who, string id, ObjectRef? station, double points) => Risk;
    public int CraftExtra(ObjectRef who, string id, ObjectRef? station) => Extra;
    public void Crafted(ObjectRef who, string id, ObjectRef? station, bool worked) => TellObject(who, $"CRAFTED {id} {station?.Call<string>("Short") ?? "nowhere"} {worked}\\n");
}
'''
KNIFE = '''// @inherit /std/weapon
public class CtKnife : Weapon
{
    public override void Create() { Name = "test knife"; Ids.Add("knife"); ShortDesc = "a test knife"; LongDesc = "A knife for a test."; DamageMin = 2; DamageMax = 2; ToHit = 100; Category = "dagger"; Value = 1; }
}
'''
OIL = '''// @inherit /std/consumable
public class CtOil : Consumable
{
    private ObjectRef? blade;
    public override void Create() { Name = "oil"; Ids.Add("oil"); ShortDesc = "a flask of oil"; LongDesc = "Oil."; UseVerb = "spread"; Recovery = 1.0; UseMessage = "You spread the oil."; }
    public override void Init() { AddAction("spread", Spread); }
    private bool Spread(string args)
    {
        blade = Present(args, ThisPlayer()!);
        if (blade == null) { NotifyFail("On what?"); return false; }
        Write("ASKED " + ThisPlayer()!.Call<bool>("UseCarried", Self) + "\\n");
        return true;
    }
    protected override void OnUse(ObjectRef user)
    {
        blade!.Call<bool>("SetProperty", "oil", "2");
        TellObject(user, "COATED " + blade.Call<bool>("SetProperty", "coating", "/domains/sktest/keeper") + "\\n");
    }
}
'''
KIT = '''// @inherit /std/item
public class CtKit : Item
{
    public override void Create() { Name = "kit"; Ids.Add("kit"); ShortDesc = "a small kit"; LongDesc = "A kit."; Value = 1; }
    public bool IsStation() => true;
    public string QueryStationKind() => "test still";
}
'''
TABLES = '''// @inherit /std/craft_data
public class CtTables : CraftData
{
    public override void Create()
    {
        Proficiency("mixing", "Mixing", "making", "Mixing things."); Proficiency("butchery", "Butchery", "gathering", "Cutting meat.");
        Difficulty("simple", 0); Station("test still", "Test Still", "mixing");
        Gather("butcher", "butchery", "meat cleaver");
        Material("reed", "/domains/sktest/reed", ""); Material("sac", "/domains/sktest/sac", "");
        Beast("viper", "Viper", 0, 0, 1, organs: "sac");
        Number("success.base", 100);
    }
}
'''
SET = '''// @inherit /std/recipe_set
public class CtSet : RecipeSet
{
    public override void Create()
    {
        Recipe("draught", "Draught").Needs("reed").At("test still").Skill("mixing", "simple").Makes("sac").Discovery("known").Overseer("/domains/sktest/keeper");
    }
}
'''


def stuff(cls, name, path="material"):
    return f'''// @inherit /std/{path}
public class {cls} : Material
{{
    public override void Create() {{ Name = "{name}"; Ids.Add("{name}"); ShortDesc = "a {name}"; LongDesc = "A {name}."; Value = 1; }}
}}
'''


CLEAVER = '''// @inherit /std/tool
public class CtCleaver : Tool
{
    public override void Create() { Name = "cleaver"; Ids.Add("cleaver"); ShortDesc = "a cleaver"; LongDesc = "A cleaver."; ToolType = "meat cleaver"; Value = 1; }
}
'''
FEEL = '''    protected override void OnDamaged(int applied, string kind, ObjectRef? from)
    {
        foreach (var u in Users().Where(u => Environment(u) == Environment())) TellObject(u, $"FELT {applied} {(kind == "" ? "none" : kind)} from {from?.Call<string>("QueryName") ?? "none"}\\n");
    }
'''
PROBE = '''// @inherit /std/thing
public class CtProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("ct", Do); }
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        ObjectRef Of(string n) => n == "me" ? me : Present(n, me) ?? Present(n, Environment(me)!)!;
        switch (w[0])
        {
            case "give": MoveObject(CloneObject("/domains/sktest/" + w[1]), me); break;
            case "force": Write("FORCED " + me.Call<bool>("UseCarried", Of(w[1])) + "\\n"); break;
            case "blow": Of("knife").Call("BlowLanded", me, Of(w[1]), 3); Write("BLEW\\n"); break;
            case "mod": Of(w[1]).Call("AddEffect", "odd", "Odd", 40, w[2], 1.0, 0); break;
            case "hurt": me.Call("TakeDamage", int.Parse(w[1]), null); break;
            case "heal": Write("HEALED " + me.Call<int>("Heal", int.Parse(w[1])) + "\\n"); break;
            case "teach": Write("TAUGHT " + LoadObject("/secure/crafting").Call<string>("Teach", me, "draught") + "\\n"); break;
            case "rule": LoadObject("/domains/sktest/keeper").Call("Set", w[1], int.Parse(w[2]), int.Parse(w[3])); break;
            case "foes": Write("FOES " + Of(w[1]).Call<int>("QueryEnemiesHere") + "\\n"); break;
            case "bar": Write("BARRED " + me.Call<bool>("BarAction", w[1], int.Parse(w[2])) + "\\n"); break;
            case "quest": me.Call("SetQuest", w[1], 1, "The Dotted Quest", ""); break;
            case "slay": Of(w[1]).Call("TakeDamage", 9999, me); break;
        }
        Write("CT done\\n");
        return true;
    }
}
'''


def main():
    run = k.Run("coating")
    os.makedirs(os.path.join(run.mudlib, "crafting"), exist_ok=True)
    os.makedirs(os.path.join(run.mudlib, "recipes"), exist_ok=True)
    run.write("/crafting/ct_tables", TABLES)
    run.write("/recipes/ct_set", SET)
    quiet = "Armor = -100; NoRecovery = true;"
    for name, src in (("keeper", KEEPER), ("knife", KNIFE), ("oil", OIL), ("kit", KIT), ("reed", stuff("CtReed", "reed")), ("sac", stuff("CtSac", "sac")), ("cleaver", CLEAVER),
                      ("axe", CLEAVER.replace("CtCleaver", "CtAxe").replace("meat cleaver", "butcher's cleaver").replace("cleaver\"", "axe\"", 3)),  # the tool a game may ask for instead
                      ("probe", PROBE),
                      ("dummy", k.monster("CtDummy", "dummy", vitality=5000, extra=quiet, body=FEEL)),
                      ("raver", k.monster("CtRaver", "raver", vitality=5000, extra="Armor = -100; ToHit = 100; BaseReaction = 0.5;", body=FEEL)),
                      ("viper", k.monster("CtViper", "viper", vitality=10, extra="Armor = -100;", body='    public string Meat { get; set; } = "viper";\n'))):
        run.write(D + name, src)
    try:
        w = run.start()
        for what in ("probe", "dummy"):
            w.command(f"clone {D}{what}")
        w.command("drop probe")
        w.command("get probe")
        for what in ("knife", "oil", "kit", "reed", "reed", "reed", "reed", "cleaver", "axe"):
            w.command("ct give " + what)

        # ---- a coating, and an item's own verb ----
        check("a bare knife has no line", "yes" if "oil" not in w.command("look at knife") else "no", "yes")
        check("nobody else can use the item for its carrier", w.command("ct force oil"), "FORCED False")
        check("the item's own verb is taken", w.command("spread knife"), "ASKED True")
        check("and its work is done", t.quiet(w, 2.0) + w.command("look at knife"), "wet with oil: 2 left")
        check("nobody but the wielder can report a blow", "yes" if "OILED" not in w.command("ct blow dummy") else "no", "yes")
        w.command("wield knife")
        text = w.command("kill dummy") + t.quiet(w, 25.0)
        check("each blow that lands tells the coating", text, "OILED Dummy did=some left=1", "OILED Dummy did=some left=0")
        check("the coat ends when its program clears it", str(text.count("OILED")), "2")
        check("poison is a kind a creature can feel", text, "FELT 5 poison from")
        check("the line is gone", "yes" if "oil" not in w.command("look at knife") else "no", "yes")

        # ---- a blow gone astray ----
        w.command(f"clone {D}raver")
        w.command("ct mod raver misdirect=100")
        text = w.command("kill raver") + t.quiet(w, 14.0)
        check("a misdirected creature strikes its friend", text, "lashes out at the wrong target!", "from Raver")
        w.command("unwield knife")
        check("the two are not enemies for it", w.command("ct foes raver"), "FOES 1")

        # ---- Vitality that does not come back ----
        w.command("ct slay dummy")
        w.command("ct slay raver")
        t.quiet(w, 1.0)
        w.command("ct hurt 12")
        check("healing is whole", w.command("ct heal 4"), "HEALED 4")
        w.command("ct give oil")
        w.command("ct bar use 30")
        check("a character barred from use keeps the item", w.command("spread knife"), "You cannot use anything for")
        w.command("ct bar use 0")
        w.command("ct quest area.dotted")
        check("a quest id may have a dot", w.command("quests"), "The Dotted Quest")
        w.command("ct mod me vitality_gain_pct=-50")
        check("healing is halved", w.command("ct heal 4"), "HEALED 2")
        w.command("ct mod me vitality_gain_pct=-100")
        check("healing is stopped", w.command("ct heal 4"), "HEALED 0")

        # ---- organs ----
        w.command(f"clone {D}viper")
        w.command("ct slay viper")
        text = "".join(w.command("butcher viper") + t.quiet(w, 8.0) for _ in range(1))
        check("a beast with organs and no meat can be butchered", text, r"viper")
        check("butchering it uses the one chance", w.command("butcher viper"), absent=("Its meat",))

        # ---- an overseer, a carried station, brew ----
        w.command("ct rule No,_not_you. 0 0")
        check("nobody finds by experiment what the overseer refuses them", w.command("combine reed") + t.quiet(w, 6.0), "nothing comes of it")
        t.quiet(w, 3.0)
        w.command("ct teach")
        t.quiet(w, 3.0)
        w.command("ct rule No,_not_you. 0 0")
        check("the overseer refuses", w.command("brew draught"), "No,_not_you.")
        check("and recipe says so", w.command("recipe draught"), "Not yet: No,_not_you.")
        w.command("ct rule _ 0 2")
        check("a carried station serves, with the overseer's extra units", w.command("brew draught") + t.quiet(w, 8.0), "CRAFTED draught a small kit True", "using")
        check("one reed was used for them", w.command("inventory"), "a reed (x3)", " sac")
        w.command("ct rule _ 95 0")
        check("recipe shows the risk", w.command("recipe draught"), "95 in 100")
        text = "".join(w.command("brew draught") + t.quiet(w, 8.0) for _ in range(3))
        check("work can go wrong", text, "It goes wrong.", "CRAFTED draught a small kit False")
        check("and the ingredients are gone", w.command("brew draught"), "you still need")
    except BaseException:
        run.abort()
        raise
    run.finish("coating")


if __name__ == "__main__":
    main()
