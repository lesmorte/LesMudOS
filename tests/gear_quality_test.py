#!/usr/bin/env python3
"""What quality does for gear, and recipes made by name (docs/BUILDING.md, "Quality and stacks" and "Crafting").

Starts the driver on a temporary copy of the mudlib with fixtures of its own.
Checks: a weapon's damage, a body piece's, a shield's and a helm's Vitality and a caster's staff's attribute at every quality; that nothing else gains, and that a
piece may opt out; a maker's mark on what a craft makes, if the world's program gives one; that the wearer and the wielder feel it and appraise says it; a poor weapon that cannot do less than its least; two taught recipes from the same
materials, each made by its name, neither found by combine; a secret recipe by name refused, and an ordinary pair still a clash.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5870 python3 tests/gear_quality_test.py
"""
import os
import re
import sys

os.environ.setdefault("LESMUDOS_TEST_PORT", "5870")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import testlib as t  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402


def item(cls, base, name, fields):
    return f'''// @inherit /std/{base.lower()}
public class {cls} : {base}
{{
    public override void Create() {{ Name = "{name}"; Ids.Add("{name}"); ShortDesc = "a {name}"; LongDesc = "A {name}."; Value = 10; {fields} }}
}}
'''


FILES = {
    "blade": item("GqBlade", "Weapon", "blade", 'DamageMin = 10; DamageMax = 14; ToHit = 1; Category = "sword";'),
    "twig": item("GqTwig", "Weapon", "twig", 'DamageMin = 2; DamageMax = 2; Category = "mace";'),
    "rod": item("GqRod", "Weapon", "rod", 'DamageMin = 5; DamageMax = 8; Category = "staff"; AttributeBonus["insight"] = 1;'),
    "crook": item("GqCrook", "Weapon", "crook", 'DamageMin = 5; DamageMax = 8; Category = "staff"; AttributeBonus["insight"] = 1; AttributeBonus["spirit"] = 2;'),
    "relic": item("GqRelic", "Weapon", "relic", 'DamageMin = 10; DamageMax = 14; Category = "sword"; QualityCounts = false;'),
    "coat": item("GqCoat", "Armor", "coat", 'ArmorValue = 2; Slot = "body"; Category = "light"; MaxVitalityBonus = 4;'),
    "buckler": item("GqBuckler", "Armor", "buckler", 'ArmorValue = 1; Slot = "shield";'),
    "helm": item("GqHelm", "Armor", "helm", 'ArmorValue = 1; Slot = "head"; Category = "light";'),
    "robe": item("GqRobe", "Armor", "robe", 'ArmorValue = 0; Slot = "body"; Category = "light";'),
    "charm": item("GqCharm", "Armor", "charm", 'ArmorValue = 1; Slot = "trinket";'),
    "bar": item("GqBar", "Material", "bar", ""),
    "hide": item("GqHide", "Material", "hide", ""),
    "offcut": item("GqOffcut", "Material", "offcut", ""),
    "rag": item("GqRag", "Material", "rag", ""),
}
TABLES = '''// @inherit /std/craft_data
public class GqTables : CraftData
{
    public override void Create()
    {
        Proficiency("forging", "Forging", "making", "Metal."); Difficulty("simple", 0);
        Material("bar", "/domains/sktest/bar", ""); Material("hide", "/domains/sktest/hide", ""); Material("rag", "/domains/sktest/rag", "");
        Material("offcut", "/domains/sktest/offcut", "");
    }
}
'''
SET = '''// @inherit /std/recipe_set
public class GqSet : RecipeSet
{
    public override void Create()
    {
        Recipe("test_blade", "Test Blade").Needs("bar", 3).Needs("hide").Skill("forging", "simple").Makes("/domains/sktest/blade").ByName();
        Recipe("test_helm", "Test Helm").Needs("bar", 1).Needs("hide").Skill("forging", "simple").Makes("/domains/sktest/helm").ByName();
        Recipe("lost_blade", "Lost Blade").Needs("bar").Skill("forging", "simple").Makes("/domains/sktest/blade").Discovery("secret").ByName();
        Recipe("cut_hide", "Cut Hide").Needs("hide").Needs("rag").Skill("forging", "simple").Makes("offcut", 2).ByName();
        Recipe("rag_one", "Rag One").Needs("bar").Needs("rag").Skill("forging", "simple").Makes("/domains/sktest/robe");
        Recipe("rag_two", "Rag Two").Needs("bar", 2).Needs("rag").Skill("forging", "simple").Makes("/domains/sktest/robe");
    }
}
'''
CONFIG = '''// @inherit /std/world
public class WorldConfig : World
{
    public override void Create() { StartRoom = "/domains/town/square"; CraftMarks = "/domains/sktest/marker"; }
}
'''
MARKER = '''// @inherit /std/thing
public class GqMarker : Thing
{
    private bool begun;
    private string told = "";
    public override void Create() { Name = "marker"; }
    public void Begin() { begun = true; told = ""; }
    public string QueryTold() => told;
    public string CraftMark(ObjectRef who, string recipe, int quality, int count)
    {
        told = $"{recipe} q{quality} n{count} by {PreviousObject()?.ProgramPath}";
        return begun ? who.Call<string>("QueryName") ?? "" : "";
    }
}
'''
PROBE = '''// @inherit /std/thing
// @use /std/item
public class GqProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override string? Short() => "a probe";
    public override void Init() { AddAction("gq", Do); }
    private bool Do(string args)
    {
        var me = ThisPlayer()!;
        var w = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var crafting = LoadObject("/secure/crafting");
        switch (w[0])
        {
            case "give": for (var i = 0; i < int.Parse(w[2]); i++) CreateIn("/domains/sktest/" + w[1], 1, Item.Common, me); break;
            case "set": Write("SET " + Present(w[1], me)!.Call<bool>("SetQuality", int.Parse(w[2])) + "\\n"); break;
            case "table":
                var ob = CloneObject("/domains/sktest/" + w[1]);
                var line = new List<string>();
                for (var q = 0; q <= 5; q++)
                {
                    ob.Call<bool>("SetQuality", q);
                    line.Add(w[2] == "damage" ? ob.Call<int>("QueryDamageMin") + "-" + ob.Call<int>("QueryDamageMax")
                        : w[2] == "vitality" ? ob.Call<int>("QueryMaxVitalityBonus").ToString() : ob.Call<int>("QueryAttributeBonus", w[2]).ToString());
                }
                ob.Call("Destruct");
                Write("TABLE " + string.Join(" ", line) + ".\\n");
                break;
            case "me": Write($"ME {me.Call<int>("QueryDamageMin")}-{me.Call<int>("QueryDamageMax")} vitality {me.Call<int>("QueryMaxVitality")} insight {me.Call<int>("QueryAttribute", "insight")}.\\n"); break;
            case "begin": LoadObject("/domains/sktest/marker").Call("Begin"); break;
            case "told": Write("TOLD " + LoadObject("/domains/sktest/marker").Call<string>("QueryTold") + "\\n"); break;
            case "state": Write("STATE " + Present(w[1], me)!.Call<string>("QueryState") + "\\n"); break;
            case "appraise": Write(Present(w[1], me)!.Call<string>("Appraisal") + "\\n"); break;
            case "teach": Write("TAUGHT " + crafting.Call<string>("Teach", me, w[1]) + "\\n"); break;
            case "match": Write("MATCH [" + crafting.Call<string>("QueryMatch", w.Skip(1).ToList()) + "]\\n"); break;
            case "wrong": Write("WRONG " + string.Join(" || ", crafting.Call<List<string>>("QueryProblems")!) + " CLASHES " + string.Join(" || ", crafting.Call<List<string>>("QueryClashes")!) + "\\n"); break;
        }
        Write("GQ done\\n");
        return true;
    }
}
'''


def main():
    run = k.Run("gear_quality")
    for folder in ("crafting", "recipes"):
        os.makedirs(os.path.join(run.mudlib, folder), exist_ok=True)
    run.write("/crafting/gq_tables", TABLES)
    run.write("/recipes/gq_set", SET)
    run.write(D + "probe", PROBE)
    run.write(D + "marker", MARKER)
    run.write("/world/config", CONFIG)
    for name, src in FILES.items():
        run.write(D + name, src)
    try:
        w = run.start()
        w.command(f"clone {D}probe")
        w.command("drop probe")
        w.command("get probe")

        # ---- every quality, Poor to Legendary ----
        for name, what, want in (
                ("blade", "damage", "10-13 10-14 10-15 11-15 11-16 12-16"),
                ("twig", "damage", "2-2 2-2 2-3 3-3 3-4 4-4"),
                ("rod", "damage", "5-8 5-8 5-8 5-8 5-8 5-8"), ("rod", "insight", "1 1 1 2 3 3"), ("rod", "spirit", "0 0 0 0 0 0"),
                ("crook", "spirit", "2 2 2 3 4 4"), ("crook", "insight", "1 1 1 1 1 1"),
                ("blade", "insight", "0 0 0 0 0 0"), ("relic", "damage", "10-14 10-14 10-14 10-14 10-14 10-14"),
                ("coat", "vitality", "4 4 5 6 7 7"), ("buckler", "vitality", "0 0 1 2 3 3"), ("helm", "vitality", "0 0 1 2 3 3"),
                ("robe", "vitality", "0 0 0 0 0 0"), ("charm", "vitality", "0 0 0 0 0 0")):
            check(f"{name}: {what} by quality", w.command(f"gq table {name} {what}"), f"TABLE {want}.".replace(".", r"."))

        # ---- worn and wielded ----
        for name in ("blade", "coat", "rod"):
            w.command(f"gq give {name} 1")
        w.command("wield blade")
        w.command("wear coat")
        before = re.search(r"ME (\S+) vitality (\d+) insight (\d+)", w.command("gq me"))
        check("the wielder strikes with the blade", before.group(1), "10-14")
        w.command("gq set blade 4")
        w.command("gq set coat 4")
        after = re.search(r"ME (\S+) vitality (\d+)", w.command("gq me"))
        check("a masterwork blade strikes harder", after.group(1), "11-16")
        check("a masterwork coat gives three Vitality", str(int(after.group(2)) - int(before.group(2))), "3")
        check("appraise says the damage", w.command("gq appraise blade"), "Damage 11-16, to hit +1", "masterwork")
        check("and look says what the work adds", w.command("look at blade"), "Its masterwork workmanship does 1 to 2 more damage.")
        check("and of the coat", w.command("look at coat"), "Its masterwork workmanship gives 3 more Vitality to its wearer.")
        check("appraise says the Vitality", w.command("gq appraise coat"), "Armor 2, max Vitality +7")
        w.command("unwield blade")
        w.command("wield rod")
        w.command("gq set rod 4")
        check("a masterwork rod gives two Insight more", str(int(re.search(r"insight (\d+)", w.command("gq me")).group(1)) - int(before.group(3))), "3")
        check("and says so", w.command("gq appraise rod"), "The workmanship adds 2 to Insight.")
        check("look too", w.command("look at rod"), "Its masterwork workmanship gives 2 more Insight.")
        w.command("gq set blade 0")
        check("a poor blade says so", w.command("look at blade"), "Its poor workmanship does up to 1 less damage.")
        w.command("gq set blade 1")
        check("a common one says nothing", w.command("look at blade"), "A blade.", absent=("workmanship",))

        # ---- made by name ----
        wrong = w.command("gq wrong")
        check("two recipes by name share their materials", wrong, "WRONG", absent=("test_blade", "test_helm"))
        check("a secret one by name is refused", wrong, "lost_blade", "nobody could learn it")
        check("an ordinary pair still clashes", wrong, "'rag_two'", "clashes with 'rag_one'")
        w.command("gq give bar 6")
        w.command("gq give hide 3")
        check("the matcher does not see them", w.command("gq match bar hide"), "MATCH []")
        check("combine does not find them", w.command("combine bar and hide") + t.quiet(w, 6.0), "nothing comes of it")
        check("an untaught one cannot be made", w.command("craft test blade"), "You do not know a recipe called")
        check("both are taught", w.command("gq teach test_blade") + w.command("gq teach test_helm"), "TAUGHT ok")
        check("one by its name", w.command("craft test helm") + t.quiet(w, 8.0), "You make a", "helm", "using a bar and a hide")
        check("and the other", w.command("craft test blade") + t.quiet(w, 8.0), "You make a", "blade", "using 3 bars and a hide")
        check("too little for a third", w.command("craft test blade"), "you still need 1 more bar")
        check("combine finds nothing even when they are known", w.command("combine bar and hide") + t.quiet(w, 6.0), "nothing comes of it")
        # ---- a maker's mark ----
        check("a craft its program gives no name to has no mark", w.command("look at helm"), "A helm.", absent=("Made by",))
        w.command("gq begin")
        w.command("gq give bar 3")
        w.command("gq give rag 1")
        w.command("gq give hide 2")
        w.command("gq teach cut_hide")
        w.command("drop all helm")
        check("the marker is told", w.command("craft test helm") + t.quiet(w, 8.0) + w.command("gq told"), "You make a", "TOLD test_helm q", " by /secure/crafting")
        check("a helm of the marked has a mark", w.command("look at helm"), "Made by Chief.")
        check("appraise says so", w.command("gq appraise helm"), "Made by Chief.")
        check("what stacks has none", w.command("craft cut hide") + t.quiet(w, 8.0) + w.command("look at offcut"), "You make", absent=("Made by",))
        w.command("save")
        check("and it is saved with the thing", w.command("gq state helm"), "p.maker=Chief")
        check("help says so", w.command("help combine"), "someone has to teach it")
    except BaseException:
        run.abort()
        raise
    run.finish("gear_quality")


if __name__ == "__main__":
    main()
