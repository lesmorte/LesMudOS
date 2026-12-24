#!/usr/bin/env python3
"""The hooks of a fight that depend on who, where and what it is fought against (docs/BUILDING.md, "Stances, marks, wards with a hold and forced targets").

Starts the driver on a temporary copy of the mudlib with fixtures of its own (a calling with one skill for each hook, creatures, a banner, a second room, and a
gated door with phrases for its verbs).
Checks: an effect that ends when its bearer moves (an exit, a flight), and one that does not; a creature made to fight somebody else for some seconds; a blow that
cannot be dodged; a ward that tells its skill what it refused, refuses melee blows only, and ends with the object it is tied to; marks (steps, armour, points to hit
for the holder and for every player, a mark for one blow, one creature at a time, two holders not adding up); a skill's own numbers against this target; a skill
usable once a fight; the bar on every action with a wind-up; a flight that cannot fail; slipping out of a fight into the next room, unseen; healing received;
armour that helps to dodge; the most gold a creature carries; phrases on a gated exit; a skill whose command word has another meaning.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=5840 python3 tests/fight_hooks_test.py
"""
import os
import re
import sys

os.environ.setdefault("LESMUDOS_TEST_PORT", "5840")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import testlib as t  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402

FREE = 'Reaction = true; Effect("wait", 1);'
SKILLS = {
    "fh_plant": ("FhPlant", "Plant", "plant", f'        Summary = "Stand."; Target = "none"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        user.Call("AddEffect", "plant", "Planted", 60, "armor=3", 1.0, 0);
        user.Call("AddEffect", "loose", "Loose", 60, "armor=1;exit_detail=1", 1.0, 0);
        TellObject(user, "PLANTED " + user.Call<bool>("EndEffectOnMove", "plant", "You leave your place.") + " " + user.Call<bool>("EndEffectOnMove", "nothing", "") + "\\n");
    }
'''),
    "fh_jeer": ("FhJeer", "Jeer", "jeer", f'        Summary = "Draw them."; Target = "none"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        foreach (var o in AllInventory(Environment(user)!).ToList())
            if (o.IsAlive && o != user && o.Call<bool>("IsCreature")) TellObject(user, "JEER " + o.Call<string>("QueryName") + " " + o.Call<bool>("Provoke", user, 6) + "\\n");
    }
'''),
    "fh_sure": ("FhSure", "Sure", "sure", f'        Summary = "A sure blow."; IsAttack = true; Target = "enemy"; ToHitBonus = 60; NoDodge = true; BlowWords.Add("surely strike {{target}}|surely strikes you|surely strikes {{target}}"); {FREE}', ""),
    "fh_jab": ("FhJab", "Jab", "jab", f'        Summary = "A jab."; IsAttack = true; Target = "enemy"; ToHitBonus = 60; {FREE}', ""),
    "fh_turn": ("FhTurn", "Turn", "turn", f'        Summary = "Turn a blow."; Target = "none"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "WARD " + user.Call<bool>("GrantWard", 1, 20, "", Self, true, (ObjectRef?)null, "") + "\\n");
    public override void OnWard(ObjectRef user, ObjectRef attacker, int damage) { TellObject(user, "TURNED " + damage + "\\n"); attacker.Call("TakeDamage", 7, user); }
'''),
    "fh_banner": ("FhBanner", "Banner", "banner", f'        Summary = "A ward by a banner."; Target = "none"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        var post = CloneObject("/domains/sktest/banner");
        TellObject(user, "AWAY " + user.Call<bool>("GrantWard", 2, 30, "", (ObjectRef?)null, false, post, "") + "\\n");
        MoveObject(post, Environment(user)!);
        TellObject(user, "HELD " + user.Call<bool>("GrantWard", 2, 30, "", (ObjectRef?)null, false, post, "The ward goes with the banner.") + " " + user.Call<int>("QueryWard") + "\\n");
    }
'''),
    "fh_furl": ("FhFurl", "Furl", "furl", f'''
        Summary = "Take the banners down."; Target = "none"; {FREE}''', '''
    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        foreach (var o in AllInventory(Environment(user)!).ToList()) if (o.IsAlive && o.Call<string>("QueryName") == "Banner") o.Call("Furl");
    }
'''),
    "fh_note": ("FhNote", "Note", "note", f'        Summary = "Mark one."; Target = "enemy"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        if (target == null) return;
        var steps = user.Call<ObjectRef>("QueryMarked", "note") == target ? Math.Min(3, user.Call<int>("QueryMarkSteps", "note") + 1) : 1;
        user.Call<bool>("PlaceMark", target, "note", 30, steps, "armor=-1;tohit=2");
        TellObject(user, $"NOTE steps={user.Call<int>("QueryMarkSteps", "note")} on={user.Call<ObjectRef>("QueryMarked", "note")?.Call<string>("QueryName")} armor={target.Call<int>("QueryArmor")} mine={target.Call<int>("QueryMarkToHit", user)}\\n");
    }
'''),
    "fh_point": ("FhPoint", "Point", "point", f'        Summary = "Mark one for all."; Target = "enemy"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        TellObject(user, "POINT " + user.Call<bool>("PlaceMark", target!, "point", 4, 0, "tohit=1;all=1") + " " + user.Call<bool>("PlaceMark", target!, "aim", 20, 0, "tohit=5;blows=1") + "\\n");
    }
'''),
    "fh_look": ("FhLook", "Read", "readmarks", f'        Summary = "Read the marks."; Target = "friend"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        TellObject(user, $"READ tohit={target!.Call<int>("QueryMarkToHit", user)} armor={target.Call<int>("QueryArmor")} dodge={target.Call<int>("QueryDodge")} gold={target.Call<int>("QueryGoldMax")} heal={user.Call<int>("ScaleHealingFor", 100, target)} on={target.Call<ObjectRef>("QueryProvokedBy")?.Call<string>("QueryName") ?? "none"}\\n");
    }
'''),
    "fh_self": ("FhSelf", "Myself", "myself", f'        Summary = "Read oneself."; Target = "none"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        TellObject(user, $"SELF armor={user.Call<int>("QueryArmor")} dodge={user.Call<int>("QueryDodge")} ward={user.Call<int>("QueryWard")} heal={user.Call<int>("ScaleHealingFor", 100, user)} sneaking={user.Call<bool>("QuerySneaking")} spent={user.Call<bool>("QueryFightUseSpent", "fh_once")}\\n");
    }
'''),
    "fh_glow": ("FhGlow", "Glow", "glow", f'        Summary = "Heals better."; Target = "none"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => user.Call("AddEffect", "glow", "Glow", 60, "healing_received_pct=10", 1.0, 0);
'''),
    "fh_hammer": ("FhHammer", "Hammer", "hammer", f'        Summary = "By the mark."; IsAttack = true; Target = "enemy"; DamageFactor = 1.0; {FREE}', '''    public override int QueryToHitAgainst(ObjectRef user, ObjectRef target) => user.Call<int>("QueryMarkSteps", "note") > 0 ? 100 : -100;
    public override int QueryDamageAgainst(ObjectRef user, ObjectRef target) => 100;
    public override double QueryFactorAgainst(ObjectRef user, ObjectRef target) => user.Call<int>("QueryMarkSteps", "note") is > 1 and var n ? n : 0;
    public override void OnHit(ObjectRef user, ObjectRef target, int damage) { if (user.Call<int>("QueryMarkSteps", "note") > 1) user.Call<bool>("ClearMark", "note"); }
'''),
    "fh_once": ("FhOnce", "Once", "single", f'        Summary = "Once a fight."; Target = "none"; OncePerFight = true; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "ONCE\\n");
'''),
    "fh_hush": ("FhHush", "Hush", "hush", f'        Summary = "No wind-ups."; Target = "friend"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "HUSH " + target!.Call<bool>("BarAction", "prepare", 12) + "\\n");
'''),
    "fh_slow": ("FhSlow", "Long Blow", "longblow", '        Summary = "A long blow."; IsAttack = true; Target = "enemy"; Preparation = 1.0; WindUp = "draws back";', ""),
    "fh_away": ("FhAway", "Away", "away", f'        Summary = "A sure flight."; Target = "none"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target) => user.Call("AddEffect", "away", "Away", 60, "sure_flee=1", 1.0, 0);
'''),
    "fh_snuff": ("FhSnuff", "Pinch", "snuff", f'''
        Summary = "A word with another meaning."; Target = "none"; YieldsWord = true; {FREE}''', '''
    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "PINCH\\n");
'''),
    "fh_value": ("FhValue", "Worth", "value", f'''
        Summary = "A word a shop knows too."; Target = "friend"; YieldsWord = true; {FREE}''', '''
    public override void Resolve(ObjectRef user, ObjectRef? target) => TellObject(user, "WORTH " + (target?.Call<string>("QueryName") ?? "none") + "\\n");
'''),
    "fh_out": ("FhOut", "Vanish", "vanish", f'        Summary = "Gone."; Target = "none"; {FREE}', '''    public override void Resolve(ObjectRef user, ObjectRef? target) { var way = user.Call<string>("SlipOut"); TellObject(user, "OUT [" + way + "]\\n"); }
'''),
}
SNEAK = k.skill("SneakSkill", "Sneak", "sneak", '''        Summary = "Move quietly."; Target = "none";''', '''    public int QueryRoomCostAt(int rank) => 1;
    public int QueryNoticeAt(int rank) => 0;
''')
FISTS = k.trait("FhFists", "Steady Fists", '        Mods["unarmed_min"] = 0; Mods["unarmed_max"] = 0;')
MAIN = k.calling("FhMainClass", "fhmain", skills=tuple(SKILLS) + ("sneak",))

HALL = """// @inherit /std/room
public class SkHall : Room
{
    public override void Create() { ShortDesc = "The Skill Hall"; LongDesc = "A room made for a skill test."; ResetSeconds = 3000; Exits["north"] = "/domains/sktest/yard"; }
}
"""
YARD = """// @inherit /std/room
public class SkYard : Room
{
    public override void Create()
    {
        ShortDesc = "The Skill Yard"; LongDesc = "A yard made for a skill test."; ResetSeconds = 3000; Exits["south"] = "/domains/sktest/hall";
        GatedExit("down", "/domains/sktest/cellar", "fh-hatch", "open hatch", "climb down", "knock"); AddDetail("floor", "A floor."); GateDetail("floor");
    }
}
"""
CELLAR = """// @inherit /std/room
public class SkCellar : Room
{
    public override void Create() { ShortDesc = "The Skill Cellar"; LongDesc = "A cellar made for a skill test."; Exits["up"] = "/domains/sktest/yard"; }
}
"""
COAT = """// @inherit /std/armor
public class FhCoat : Armor
{
    public override void Create() { Name = "Coat"; Ids.Add("coat"); ShortDesc = "a coat"; LongDesc = "A coat."; Slot = "body"; Category = "light"; ArmorValue = 0; Value = 1; StatBonus["dodge"] = 3; }
}
"""
BANNER = """// @inherit /std/thing
public class FhBannerPost : Thing
{
    public override void Create() { Name = "Banner"; Ids.Add("banner"); }
    public override string? Short() => "a banner";
    public override bool CanGet() => false;
    public void Furl() => Destruct(Self);
}
"""
SEAT = """// @inherit /std/pclass
public class FhSeat : PlayerClass
{
    public override void Create()
    {
        ClassName = "Seat"; Title = "Sitter"; Tagline = "A test-only seat."; Tier = "advanced"; Parent = "fhmain"; Description = "A fixture."; Hidden = true;
        Require("level", "5"); Require("class", "fhmain"); Require("hidden", "fhseat");
        QuestId = "fh-quest"; GateKey = "fh-hatch"; SerialBase = 10; SummonsItem = "/domains/sktest/paper";
        SummonsFound = "A slip of paper."; SummonsText = "PAPER {serial}"; BoundLine = "It stays."; GateKnock = "The hatch lifts."; GateAgain = "The hatch lifts again.";
        GateLook = "There is a hatch in it."; GateFight = "The hatch stays shut for a fight.";
    }
}
"""
PAPER = """// @inherit /std/summons
public class FhPaper : SummonsPaper
{
    public override void Create() { base.Create(); ClassId = "fhseat"; Name = "Paper"; Ids.Add("paper"); ShortDesc = "a paper"; LongDesc = "A paper."; }
}
"""
PUNCHER = k.monster("FhPuncher", "puncher", vitality=5000, extra="ToHit = 80; DamageMin = 4; DamageMax = 4; BaseReaction = 1.0; NoRecovery = true; GoldMin = 2; GoldMax = 9;",
                    actions='        AddCombatAction("punch", "Punch", preparation: 0, recovery: 0.5, windUp: "");')
ARCHER = k.monster("FhArcher", "archer", vitality=5000, extra="ToHit = 80; BaseReaction = 1.0; NoRecovery = true;",
                   actions='        AddCombatAction("shoot", "Shoot", preparation: 0, recovery: 0.5, windUp: "", reach: "ranged", damage: "piercing", tagKind: "arrow");')
SLIPPERY = k.monster("FhSlippery", "slippery", vitality=5000, extra="Dodge = 75; NoRecovery = true;")
WINDER = k.monster("FhWinder", "winder", vitality=5000, extra="ToHit = 80; BaseReaction = 1.0; NoRecovery = true;",
                   actions='        AddCombatAction("heave", "Heave", preparation: 0.5, recovery: 0.5, windUp: "heaves back");\n        AddCombatAction("tap", "Tap", preparation: 0, recovery: 0.5, windUp: "", strike: "taps.");')
DUMMY = k.monster("FhDummy", "dummy", vitality=5000, extra="NoRecovery = true; Armor = 5;")
OTHER = k.monster("FhOther", "other", vitality=5000, extra="NoRecovery = true; Armor = 5;")


def field(name, text, default=None):
    m = re.search(rf"{name}=(-?\w+)", text)
    return m.group(1) if m else default


def main():
    run = k.Run("fighthooks")
    run.write("/classes/fhmain", MAIN)
    run.write("/classes/fhseat", SEAT)
    run.write("/skills/sneak", SNEAK)
    for sid, (cls, title, command, body, extra) in SKILLS.items():
        run.write("/skills/" + sid, k.skill(cls, title, command, body, extra))
    for name, src in (("hall", HALL), ("yard", YARD), ("cellar", CELLAR), ("coat", COAT), ("banner", BANNER), ("paper", PAPER), ("puncher", PUNCHER), ("archer", ARCHER),
                      ("slippery", SLIPPERY), ("winder", WINDER), ("dummy", DUMMY), ("other", OTHER)):
        run.write(D + name, src)
    pause = lambda c, s=3.2: t.quiet(c, s)  # the gap between two reactions
    try:
        chief = run.start()
        alice = run.bring("alice", "fhmain")
        beth = run.bring("beth", "fhmain")
        for c in (alice, beth):
            c.command("verbose on")

        # ---- armour that helps to dodge
        chief.command("clone " + D + "coat")
        chief.command("drop coat")
        before = int(field("dodge", alice.command("myself"), "-1"))
        alice.command("get coat")
        alice.command("wear coat")
        pause(alice)
        after = int(field("dodge", alice.command("myself"), "-1"))
        check("dodge: a coat with StatBonus dodge 3 adds 3 points", f"{after - before}", "3")

        # ---- an effect that ends when its bearer moves
        pause(alice)
        base = int(field("armor", alice.command("myself")))
        pause(alice)
        check("place: tied to an effect that runs, not to one that does not", alice.command("plant"), "PLANTED True False")
        pause(alice)
        check("place: the stance and the loose effect hold", field("armor", alice.command("myself")), f"{base + 4}")
        out = alice.command("north")
        check("place: leaving the room ends the stance, with its line", out, "You leave your place.")
        pause(alice)
        check("place: the effect that is not tied goes along", field("armor", alice.command("myself")), f"{base + 1}")
        out = alice.command("south")
        check("place: and the line is said once", out, absent=("You leave your place.",))

        # ---- a forced target
        chief.command("clone " + D + "puncher")
        beth.command("kill puncher")
        pause(alice)
        out = alice.command("jeer")
        check("forced: the creature is made to turn, a player is not", out, "JEER Puncher True", "JEER Beth False")
        seen_a, seen_b = t.quiet(alice, 5.0), t.quiet(beth, 0.5)
        check("forced: for those seconds it strikes the one who drew it", seen_a, "you")
        check("forced: ... and says whom", f"{len(re.findall(r'puncher (?:hits|misses|strikes|punches|smashes)[^.]* you', seen_a, re.I)) >= 2}", "True")
        check("forced: read back", alice.command("readmarks puncher"), "gold=9")
        t.quiet(alice, 4.0)
        t.drain(beth, 0.3)
        t.quiet(alice, 5.0)
        out = t.quiet(beth, 0.3)
        check("forced: when the time is over it goes back to the first it fought", f"{len(re.findall(r'puncher [a-z ]+ you', out, re.I)) >= 1}", "True")
        check("forced: nobody is named any more", alice.command("readmarks puncher"), "on=none")
        chief.command("slay puncher")
        t.quiet(alice, 1.0)

        # ---- a blow that cannot be dodged
        chief.command("clone " + D + "slippery")
        text = ""
        for _ in range(8):
            text += alice.command("sure slippery") + pause(alice, 3.3)
        landed = text.count("You surely strike")  # not the ordinary blows between them, which are dodged
        chief.command("slay slippery")
        t.quiet(alice, 1.0)
        chief.command("clone " + D + "slippery")
        sure_blows = landed
        text2 = ""
        for _ in range(6):
            text2 += beth.command("jab slippery") + pause(beth, 3.3)
        check("sure: an ordinary blow against it is dodged", text2, "dodges your attack")
        check("sure: the sure blows land (eight, a natural 1 or two aside; one in four would, if they could be dodged)", f"{sure_blows >= 6}", "True")
        chief.command("slay slippery")
        t.quiet(alice, 1.0)

        # ---- a ward that answers, for melee alone
        pause(alice)
        chief.command("clone " + D + "archer")
        check("ward: granted", alice.command("turn"), "WARD True")
        alice.command("kill archer")
        out = t.quiet(alice, 6.0)
        check("ward: a blow from a distance goes through it", out, absent=("TURNED", "refused"))
        check("ward: ... and uses no charge", alice.command("myself"), "ward=1")
        chief.command("slay archer")
        chief.command("clone " + D + "puncher")
        alice.command("turn")
        alice.command("kill puncher")
        out = t.quiet(alice, 5.0)
        check("ward: a melee blow is refused and the skill is told what it would have done", out, "attack on you is refused", "TURNED 4", "(+7 damage)")
        chief.command("slay puncher")
        t.quiet(alice, 1.0)

        # ---- a ward tied to an object
        out = alice.command("banner")
        check("hold: refused for an object that is not in the room, granted for one that is", out, "AWAY False", "HELD True 2")
        pause(alice)
        out = alice.command("north")
        check("hold: leaving the object ends the ward, with its line", out, "The ward goes with the banner.")
        alice.command("south")
        pause(alice)
        alice.command("banner")
        pause(alice)
        out = alice.command("furl")
        pause(alice)
        check("hold: so does the end of the object", out + alice.command("myself"), "The ward goes with the banner.", "ward=0")

        # ---- marks
        chief.command("clone " + D + "dummy")
        chief.command("clone " + D + "other")
        pause(alice)
        got = []
        for _ in range(4):
            got.append(alice.command("note dummy"))
            pause(alice)
        check("mark: steps go up one at a time and stop where the skill says, a point of armour each", " | ".join(got),
              "steps=1 on=Dummy armor=4 mine=2", "steps=2 on=Dummy armor=3 mine=2", "steps=3 on=Dummy armor=2 mine=2")
        check("mark: ... the fourth is still three", got[3], "steps=3")
        check("mark: a second holder's mark of the same id does not add its armour", beth.command("note dummy"), "steps=1 on=Dummy armor=2")
        pause(beth)
        out = alice.command("note other")
        check("mark: a mark on another creature moves it there", out, "steps=1 on=Other armor=4")
        check("mark: ... and leaves the first with the other holder's alone", beth.command("readmarks dummy"), "armor=4 ")
        pause(alice)
        check("mark: for all and for one blow", alice.command("point dummy"), "POINT True True")
        pause(alice)
        check("mark: the holder has both", alice.command("readmarks dummy"), "tohit=6 ")
        check("mark: another player has the one for all, and their own", beth.command("readmarks dummy"), "tohit=3 ")
        pause(alice, 3.4)
        alice.command("jab dummy")
        pause(alice)
        check("mark: the blow used up the one for one blow; the short one has run out", alice.command("readmarks dummy"), "tohit=0 ")

        # ---- a skill's numbers against this target
        pause(alice)
        alice.command("note dummy")
        pause(alice)
        alice.command("note dummy")
        pause(alice)
        out = alice.command("hammer dummy") + t.quiet(alice, 0.5)
        n = [int(x) for x in re.findall(r"\(\+(\d+) damage\)", out)]
        check("against: 100 more in the roll, twice for a mark of two steps", f"{bool(n) and max(n) >= 200}", "True")
        pause(alice)
        out = alice.command("hammer dummy") + t.quiet(alice, 0.5)
        check("against: the mark was spent: the hit roll is hopeless without it (a natural 20 aside)", out, "You miss")
        chief.command("slay other")

        # ---- once in a fight
        pause(alice)
        check("once: the first time it works", alice.command("single"), "ONCE")
        pause(alice)
        check("once: a second time in the fight it does not", alice.command("single"), "You have already used Once in this fight.", absent=("ONCE",))
        chief.command("slay dummy")
        t.quiet(alice, 5.0)
        check("once: nor in the next minute, fight or none", alice.command("single"), "You cannot use Once again for", absent=("ONCE",))

        # ---- the bar on wind-ups
        chief.command("clone " + D + "winder")
        alice.command("kill winder")
        out = t.quiet(alice, 5.0)
        check("windup: it heaves", out, "heaves back")
        out = alice.command("hush winder")
        t.quiet(alice, 1.6)
        out = t.quiet(alice, 7.0)
        check("windup: barred from preparing it uses what needs none", out, "taps.", absent=("heaves back",))
        alice.command("hush me")
        check("windup: a player is refused at the command", alice.command("longblow winder"), "You cannot prepare Long Blow for")

        # ---- a flight that cannot fail, and what it ends
        pause(alice)
        alice.command("away")
        fails = 0
        for _ in range(12):
            out = alice.command("flee")
            fails += "cannot get away" in out
            alice.command("south")
            if "Skill Yard" in out:
                alice.command("kill winder")
        check("flight: twelve in a row, none fails", f"{fails}", "0")

        # ---- slipping out of a fight
        pause(alice)
        alice.command("kill winder")
        for _ in range(6):
            out = alice.command("vanish") + t.quiet(alice, 0.5)
            if "OUT [north]" in out:
                break
            pause(alice)
        check("slip: into the next room", out, "OUT [north]", "The Skill Yard")
        pause(alice)
        check("slip: and still unseen, until the next thing done", alice.command("myself"), "You are no longer sneaking.")
        out = t.quiet(alice, 4.0)
        check("slip: nothing follows", out, absent=("winder",))
        chief.command("slay winder")

        # ---- healing received
        alice.command("sneak off")
        pause(alice)
        h0 = int(field("heal", alice.command("myself")))
        pause(alice)
        alice.command("glow")
        pause(alice)
        h1 = int(field("heal", alice.command("myself")))
        check("healing: a tenth more for the one who carries it, from themselves", f"{h1}", f"{int(h0 * 1.1 + 0.5)}")

        # ---- a command word that means something else too
        beth.command("north")
        pause(alice)
        check("word: alone, it is the skill's", alice.command("snuff"), "PINCH")
        pause(alice)
        check("word: with something after it, it is what it was", alice.command("snuff coat"), absent=("PINCH", "What?"))
        check("word: a creature's name is the skill's", alice.command("value beth"), "WORTH Beth")
        pause(alice)
        check("word: a thing is not", alice.command("value coat"), "What?", absent=("WORTH",))

        # ---- the phrases of a gated exit
        t.quiet(beth, 1.0)
        for words in ("open hatch", "climb down", "knock", "climb", "open", "down"):
            check(f"gate: for one who may not pass '{words}' is an unknown word", beth.command(words), "What?")
        alice.command("look")
        chief.command("hidden grant alice fhseat")
        check("gate: the look line", alice.command("look at floor"), "There is a hatch in it.")
        check("gate: a phrase not listed is not answered", alice.command("climb tree"), absent=("hatch", "Cellar"))
        check("gate: a listed verb alone, where only its phrase is listed, is not either", alice.command("climb"), absent=("hatch", "Cellar"))
        alice.command("plant")  # its loose effect shows where the exits lead
        pause(alice)
        check("gate: who sees where the exits lead sees where this one leads", alice.command("look"), "south (to The Skill Hall)", "down (to The Skill Cellar)")
        check("gate: the phrase opens it", alice.command("climb down"), "The hatch lifts.", "The Skill Cellar")
        alice.command("up")
        check("gate: with 'the' too", alice.command("open the hatch"), "The hatch lifts", "The Skill Cellar")
        alice.command("up")
        chief.command("goto " + D + "yard")
        chief.command("clone " + D + "dummy")
        alice.command("kill dummy")
        check("gate: in a fight it has its own words", alice.command("climb down"), "The hatch stays shut for a fight.", absent=("Cellar",))
        chief.command("slay dummy")
    finally:
        run.finish("fight_hooks")
    return 1 if t.h.failures else 0


if __name__ == "__main__":
    sys.exit(main())
