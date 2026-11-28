// @inherit /std/pclass

/// <summary>
/// The demo world's one calling (docs/GAMES.md). A world's callings are files in /classes that inherit /std/pclass; the choice at character
/// creation lists every enabled one of tier "archetype" (with none, there is no choice). The numbers are the engine's plainest: a game sets its own.
/// </summary>
public class AdventurerClass : PlayerClass
{
    public override void Create()
    {
        ClassName = "Adventurer";
        Tier = "archetype";
        SortOrder = 1;
        Title = "Adventurer";
        Tagline = "Anyone who has left home to see what is out there.";
        Description = "The demo world's only calling: any weapon, any armour, a shield, and Second Wind to get back on your feet.";
        StartReaction = 2.5;
        VitalityBase = 10;
        VitalityPerLevel = 8;
        EnduranceBase = 50;
        EndurancePerLevel = 2;
        FocusBase = 50;
        FocusPerLevel = 2;
        StartAttributes = new() { ["might"] = 6, ["grace"] = 6, ["vigor"] = 6, ["insight"] = 6, ["spirit"] = 6, ["resolve"] = 6 };
        AttackRate = 1.0;
        StartGold = 20;
        Weapons.Add("*");
        ArmorTypes.AddRange(new[] { "light", "medium", "heavy" });
        Shield = true;
        Skills.Add("second_wind");
    }
}
