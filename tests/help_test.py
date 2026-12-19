#!/usr/bin/env python3
"""`help WORD` for every skill, spell and trait a character has or sees in their own `skills` list, and the two built-in topics `help reactions` and
`help choices` (`help forks`): /std/adventurer SkillHelp, /std/player CmdHelp.

Starts the driver on a temporary copy of the mudlib with fixtures of its own: a calling with an attack skill, a reaction, a spell given the title "Light"
(a word that a built-in topic already has), a trait with a help text, a skill that comes at level 3 and one at level 6, and a fork at level 1; a second
calling with a skill of its own; a hidden advanced class with a skill; and a probe (trusted game code) that gives the hidden class.
Checks: help by command word, by id and by title (any case); the title, the bracketed line of `skills`, the summary and the help text; a reaction's
wait; a trait (no bracket); a side of a fork not taken, and one taken; a skill of the "Still to come" block, and not one beyond it; a skill of
another calling answered as an unknown word is; a hidden class's skill refused to a stranger (the same words as any unknown word), refused to a
character of the same calling who has not the class, and shown to its holder; a built-in topic not shadowed by a skill of the same word; `help N`
for an open list unchanged; and the two topics.

Usage (from the repository root, after `dotnet build`):
    LESMUDOS_TEST_PORT=7300 python3 tests/help_test.py
"""
import os
import sys

os.environ.setdefault("LESMUDOS_TEST_PORT", "7300")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import smoke_test as h  # noqa: E402
import testlib as t  # noqa: E402
import skilllib as k  # noqa: E402
from skilllib import check, D  # noqa: E402

BASE = k.calling("HpBaseClass", "hpbase", skills=("hp_strike", "hp_ward", "hp_lumen", "hp_later", "hp_beyond"), traits=("hp_tough",),
                 extra='Fork("duel", 1, "hp_left", "hp_right"); SkillAt("hp_later", 3); SkillAt("hp_beyond", 6);')
OTHER = k.calling("HpOtherClass", "hpother", skills=("hp_other",))
SHADE = """// @inherit /std/pclass
public class HpShadeClass : PlayerClass
{
    public override void Create()
    {
        ClassName = "Shade"; Tier = "advanced"; Parent = "hpbase"; Hidden = true; Title = "Shade"; Tagline = "Test only."; Description = "A hidden test class.";
        Skills.Add("hp_shroud");
    }
}
"""
STRIKE = k.skill("HpStrikeSkill", "Hard Strike", "strike", '''        Summary = "A hard blow."; HelpText = "Hits hard. Costs Endurance."; IsAttack = true; Target = "enemy"; EnduranceCost = 5; Preparation = 0; Recovery = 0.5;''')
WARD = k.skill("HpWardSkill", "Ward", "ward", '''        Summary = "Wards off a blow."; HelpText = "A reaction that wards."; Reaction = true; Target = "none"; FocusCost = 3; Effect("wait", 20);''',
               '    public override void Resolve(ObjectRef user, ObjectRef? target) { }\n')
LUMEN = k.skill("HpLumenSkill", "Light", "lumen", '''        Summary = "Makes a glow."; HelpText = "The skill, not the topic."; Target = "none"; FocusCost = 2; Preparation = 0; Recovery = 0.5;''')
TOUGH = k.trait("HpToughTrait", "Toughness", 'Summary = "Harder to hit."; HelpText = "A trait that adds to your dodge."; Mods["dodge"] = 2;')
LEFT = k.skill("HpLeftSkill", "Left Turn", "left", '''        Summary = "Turns left."; HelpText = "One side of the choice."; Target = "none"; Preparation = 0; Recovery = 0.5;''')
RIGHT = k.skill("HpRightSkill", "Right Turn", "right", '''        Summary = "Turns right."; HelpText = "The other side."; Target = "none"; Preparation = 0; Recovery = 0.5;''')
LATER = k.skill("HpLaterSkill", "Later Blow", "later", '''        Summary = "A blow for later."; HelpText = "Comes at level 3."; Target = "none"; Preparation = 0; Recovery = 0.5;''')
BEYOND = k.skill("HpBeyondSkill", "Far Blow", "beyond", '''        Summary = "A blow for much later."; HelpText = "Comes at level 6."; Target = "none"; Preparation = 0; Recovery = 0.5;''')
OTHERSK = k.skill("HpOtherSkill", "Other Art", "other", '''        Summary = "An art of another calling."; HelpText = "Not yours."; Target = "none"; Preparation = 0; Recovery = 0.5;''')
SHROUD = k.skill("HpShroudSkill", "Shroud", "shroud", '''        Summary = "A secret veil."; HelpText = "Only its holder may read this."; Target = "none"; Preparation = 0; Recovery = 0.5;''')
PROBE = """// @inherit /std/thing
public class HpProbe : Thing
{
    public override void Create() { Name = "Probe"; Ids.Add("probe"); }
    public override void Init()
    {
        AddAction("hpgrant", a => { Write("GRANT " + (ThisPlayer()!.Call<string>("ApplyClass", "hpshade") ?? "ok") + "\\n"); return true; });
    }
}
"""
UNKNOWN = "New here?"


def main():
    run = k.Run("help")
    run.write("/classes/hpbase", BASE)
    run.write("/classes/hpother", OTHER)
    run.write("/classes/hpshade", SHADE)
    for name, src in (("hp_strike", STRIKE), ("hp_ward", WARD), ("hp_lumen", LUMEN), ("hp_tough", TOUGH), ("hp_left", LEFT), ("hp_right", RIGHT), ("hp_later", LATER),
                      ("hp_beyond", BEYOND), ("hp_other", OTHERSK), ("hp_shroud", SHROUD)):
        run.write("/skills/" + name, src)
    run.write(D + "probe", PROBE)
    try:
        chief = run.start()
        chief.command("clone " + D + "probe")
        alice = run.bring("alice", "hpbase")
        bob = run.bring("bob", "hpother")
        carl = run.bring("carl", "hpbase")
        dora = run.bring("dora", "hpbase")
        for c in (alice, bob, carl, dora):
            c.command("verbose on")
        t.quiet(alice, 0.5)

        # ---- a skill, by command word, id and title
        by_command = alice.command("help strike")
        check("skill: by its command word: title, command, the bracketed line, the summary and the help text", by_command,
              "Hard Strike (strike)", "[5 Endurance;", "A hard blow.", "Hits hard. Costs Endurance.", absent=(UNKNOWN,))
        check("skill: the bracket is the one `skills` shows", alice.command("skills"), by_command.split("\n")[1].strip().split("\r")[0])
        check("skill: by its id", alice.command("help hp_strike"), "Hard Strike (strike)", "A hard blow.")
        check("skill: by its title, in any case and spacing", alice.command("help HARD  strike"), "Hard Strike (strike)", "A hard blow.")
        # ---- a reaction
        out = alice.command("help ward")
        check("reaction: the bracket says reaction, the cost and its own wait", out, "Ward (ward)", "[reaction; 3 Focus; every 20 s]", "Wards off a blow.", "A reaction that wards.")
        # ---- a trait
        out = alice.command("help hp_tough")
        check("trait: by its id", out, "Toughness", "Harder to hit.", "A trait that adds to your dodge.", absent=("[", UNKNOWN))
        check("trait: by its title", alice.command("help toughness"), "Toughness", "A trait that adds to your dodge.")
        # ---- a fork side not taken
        check("fork: a side not taken, by command word", alice.command("help left"), "Left Turn (left)", "One side of the choice.", absent=(UNKNOWN,))
        check("fork: the other side, by title", alice.command("help right turn"), "Right Turn (right)", "The other side.")
        # ---- still to come
        check("still to come: the skills list names it", alice.command("skills"), "Still to come (level 3):", "Later Blow")
        check("still to come: help answers it", alice.command("help later"), "Later Blow (later)", "Comes at level 3.", absent=(UNKNOWN,))
        check("beyond: a skill farther off than the list shows is not answered", alice.command("help beyond"), UNKNOWN)
        # ---- the picker's help N is unchanged
        alice.command("choices")
        check("picker: help N with a list open is the option's own", alice.command("help 1"), "One side of the choice.", absent=(UNKNOWN, "Left Turn (left)"))
        alice.command("cancel")

        # ---- another calling's skill is an unknown word
        nothing = alice.command("help xyzzy")
        check("unknown: an unknown word lists the commands", nothing, UNKNOWN)
        check("other calling: a skill of another calling is answered as an unknown word", bob.command("help strike"), UNKNOWN)
        check("other calling: and the other way round", alice.command("help other"), UNKNOWN)
        check("other calling: bob has his own", bob.command("help other"), "Other Art (other)", "Not yours.")

        # ---- a hidden class
        carl_before = carl.command("help shroud")
        check("hidden: before it is held, a stranger gets the answer any unknown word gets", f"{carl_before == carl.command('help xyzzy')}", "True")
        check("hidden: by id too", carl.command("help hp_shroud"), UNKNOWN)
        check("hidden: and by title", carl.command("help Shroud"), UNKNOWN)
        check("hidden: skills does not list it", carl.command("skills"), absent=("Shroud",))
        check("hidden: the class is given by trusted code", carl.command("hpgrant"), "GRANT ok")
        t.quiet(carl, 0.5)
        out = carl.command("help shroud")
        check("hidden: its holder is shown it", out, "Shroud (shroud)", "A secret veil.", "Only its holder may read this.", absent=(UNKNOWN,))
        check("hidden: by id, for the holder", carl.command("help hp_shroud"), "Shroud (shroud)")
        check("hidden: another of the same calling who has not the class still gets nothing", dora.command("help shroud"), UNKNOWN)
        check("hidden: nor the other calling", bob.command("help shroud"), UNKNOWN)
        check("hidden: nor the one who was refused before", alice.command("help hp_shroud"), UNKNOWN)

        # ---- a built-in topic is not shadowed
        check("built-in: a skill with the title Light does not take over help light", alice.command("help light"), "Light: every room is lit, dim or dark.", absent=("The skill, not the topic.",))
        check("built-in: the skill is still there by its command word", alice.command("help lumen"), "Light (lumen)", "The skill, not the topic.")
        check("built-in: and by id", alice.command("help hp_lumen"), "The skill, not the topic.")

        # ---- the two topics
        out = alice.command("help reactions")
        check("topic: help reactions", out, "Reactions: a reaction is a skill you use at once, even between your own actions", "wait of its own", "one reaction every few seconds")
        check("topic: help reaction is the same", f"{alice.command('help reaction') == out}", "True")
        out = alice.command("help choices")
        check("topic: help choices", out, "Choices: at some levels your calling offers a choice of one of two", "choices", "number again to confirm it", "a trainer change it later")
        check("topic: help forks is the same", f"{alice.command('help forks') == out}", "True")
        check("topic: the general help is unchanged for a plain word", alice.command("help"), UNKNOWN, "Fighting:")
    except BaseException:
        run.abort()
        raise
    run.finish("help")


if __name__ == "__main__":
    main()
