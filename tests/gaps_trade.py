"""Fixtures and checks of the trait mods of tests/gaps_test.py: weapon reaction reduction, shop prices, sneak cost, healing others, a skill's duration and cost,
corpse part quality. Kept apart so that gaps_test.py stays readable."""
import re

import smoke_test as h  # noqa: F401
import testlib as t
import skilllib as k
from skilllib import check, D

MEND = k.skill("GpMendSkill", "Mend", "mend", '        Summary = "Mend."; Reaction = true; Target = "friend"; Effect("wait", 3);', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        TellObject(user, "MEND " + user.Call<int>("ScaleHealingFor", 20, target) + " self " + user.Call<int>("ScaleHealingFor", 20, user) + "\\n");
    }
''')
WARD = k.skill("GpWardSkill", "Ward", "ward", '        Summary = "A ward."; Reaction = true; Target = "none"; Effect("wait", 3);', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        var n = Lasting(user, 20);
        user.Call("AddEffect", "gp_ward", "Ward", n, "tohit=0", 1.0, 0);
        TellObject(user, "LASTS " + n + "\\n");
    }
''')
COSTLY = k.skill("GpCostlySkill", "Costly", "costly", '        Summary = "Costs."; Target = "none"; EnduranceCost = 20; Preparation = 0; Recovery = 0;', '''    public override void Resolve(ObjectRef user, ObjectRef? target) { TellObject(user, "You pay.\\n"); }
''')
KNACK = k.trait("GpKnackTrait", "Knack", '''        Mods["shop_pay_pct"] = -10; Mods["shop_sell_pct"] = 20; Mods["sneak_cost"] = -1; Mods["healing_others_pct"] = 25;
        Mods["duration_pct_gp_ward"] = 100; Mods["cost_less_gp_costly"] = 5; Mods["corpse_quality_beast"] = 2; Mods["weapon_reaction_reduction"] = 0.6;''')
MAUL = """// @inherit /std/weapon
public class GpMaul : Weapon
{
    public override void Create()
    {
        Name = "maul"; Ids.Add("maul"); ShortDesc = "a maul"; LongDesc = "A heavy maul."; DamageMin = 3; DamageMax = 4; ReactionMod = 1.0; Recovery = 1.0; Category = "sword";
    }
}
"""
GEM = """// @inherit /std/item
public class GpGem : Item
{
    public override void Create() { Name = "gem"; Ids.Add("gem"); ShortDesc = "a gem"; LongDesc = "A gem."; Value = 100; }
}
"""
SHOP = """// @inherit /std/shopkeeper
public class GpShop : Shopkeeper
{
    public override void Create()
    {
        Name = "Seller"; Ids.Add("seller"); ShortDesc = "the seller"; LongDesc = "A seller.";
        AddStock("/domains/sktest/gem", 100);
    }
}
"""
CLEAVER = """// @inherit /std/tool
public class GpCleaver : Tool
{
    public override void Create() { Name = "cleaver"; Ids.Add("cleaver"); ShortDesc = "a meat cleaver"; LongDesc = "A cleaver."; ToolType = "meat cleaver"; }
}
"""
BEASTS = """// @inherit /std/craft_data
public class GpBeasts : CraftData
{
    public override void Create()
    {
        Proficiency("butchery", "Butchery", "gathering", "Cutting meat.");
        Gather("butcher", "butchery", "meat cleaver");
        Beast("hare", "Hare", 3, 2, 1, meat: 2, pieces: 1, part: "pelt");
    }
}
"""
HARE = k.monster("GpHare", "hare", vitality=1, extra='Armor = -100; NoRecovery = true; Tags.Add("beast");', body='    public string Meat => "hare";\n    public int MeatPieces => 1;\n')
GPHALL = k.HALL.replace("ResetSeconds = 3000;\n    }", """ResetSeconds = 3000;
    }
    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        AddAction("gold", a => { who.Call("AddGold", int.Parse(a.Trim())); return true; });
    }""")


def reaction(c):
    m = re.search(r"Reaction Time ([0-9.]+)", c.command("score"))
    return m.group(1) if m else "?"


def gold(c):
    return t.number(r"Gold (\d+)", c.command("score"))


def piece_d(run, chief):
    chief.command("clone " + D + "shop")
    chief.command("clone " + D + "dummy")
    chars = {}
    for who, calling in (("fay", "gpplain"), ("gus", "gpknack")):
        c = run.bring(who, calling)
        c.command("verbose on")
        c.command("gold 500")
        t.quiet(c, 0.5)
        chars[who] = c
    fay, gus = chars["fay"], chars["gus"]
    # ---- weapons' reaction modifier (the existing mod weapon_reaction_reduction)
    check("reaction: the maul adds 1.0 to Reaction Time", reaction(fay), "3.5")
    check("reaction: the trait takes 0.6 off it, never below the weapon's 0", reaction(gus), "2.9")
    # ---- shop prices: what is paid, what is paid for what is sold, the picker's cost text, value and price
    check("shop: the list shows the price", fay.command("browse") + fay.command("cancel"), "100 gold")
    check("shop: the trait's list shows a tenth off", gus.command("browse"), "90 gold")
    check("shop: and the picker's cost text says it", (gus.command("1"), gus.command("cancel"))[0], "It costs 90 gold")
    check("shop: the price command", gus.command("value gem"), "costs 90 gold here")
    before = gold(gus)
    gus.command("buy gem")
    check("shop: buying takes 90", f"{before - gold(gus)}", "90")
    before = gold(fay)
    fay.command("buy gem")
    check("shop: and without the trait 100", f"{before - gold(fay)}", "100")
    check("shop: value: the trait's customer is offered 60 for a gem worth 100", gus.command("value gem"), "60 gold")
    check("shop: value: the other is offered 50", fay.command("value gem"), "50 gold")
    before = gold(gus)
    check("shop: selling pays 60", gus.command("sell gem"), "for 60 gold")
    check("shop: in the purse too", f"{gold(gus) - before}", "60")
    check("shop: the other is paid 50", fay.command("sell gem"), "for 50 gold")
    # ---- a sneaker's cost per room
    check("sneak: a room costs 3 Endurance as the skill says", fay.command("sneak"), "costs 3 Endurance")
    fay.command("sneak off")
    check("sneak: and 2 with the trait", gus.command("sneak"), "costs 2 Endurance")
    gus.command("sneak off")
    # ---- healing others
    check("healing: without the trait the same amount to another as to oneself", fay.command("mend dummy"), "MEND 20 self 20")
    out = gus.command("mend dummy")
    check("healing: with it 25% more to another (20 to 25), not to oneself", out, "MEND 25 self 20")
    t.quiet(gus, 3.5)
    # ---- a named skill's effect lasting longer
    check("duration: 20 seconds", fay.command("ward"), "LASTS 20")
    check("duration: with the trait 100% longer, for that skill", gus.command("ward"), "LASTS 40")
    # ---- a named skill costing less
    before = k.endurance(fay)
    fay.command("costly")
    check("cost: 20 Endurance", f"{before - k.endurance(fay) in (19, 20, 21)}", "True")
    before = k.endurance(gus)
    gus.command("costly")
    check("cost: 15 with the trait", f"{before - k.endurance(gus) in (14, 15, 16)}", "True")
    # ---- one quality step better on a corpse part of a creature with a tag
    chief.command("clone " + D + "cleaver")
    chief.command("drop cleaver")
    gus.command("get cleaver")
    got = []
    for attempt in range(8):
        chief.command("clone " + D + "hare")
        gus.command("kill hare")
        t.fight_until(gus, "dies", timeout=20)
        out = gus.command("butcher corpse") + t.quiet(gus, 14.0)
        if "and take" in out:
            took = out.split("and take", 1)[1].split("(with", 1)[0]
            m = re.search(r"\b(poor|fine|excellent|masterwork|legendary)\b", took)
            got.append(m.group(1) if m else "common")
            if len(got) >= 2:
                break
    print("butcher results with the trait:", got)
    check("quality: with the trait every success is fine or better (+2 over poor or common)", f"{bool(got) and all(q in ('fine', 'excellent', 'masterwork', 'legendary') for q in got)}", "True")
