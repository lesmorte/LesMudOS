// @inherit /std/skill

/// <summary>
/// The demo world's one skill (docs/GAMES.md): a breath that restores some Vitality, for Endurance. A world's skills and spells are files in
/// /skills that inherit /std/skill; a calling lists the ones it gives. Ranks: 10 / 16 / 24 Vitality.
/// </summary>
public class SecondWindSkill : Skill
{
    public override void Create()
    {
        Title = "Second Wind";
        Command = "breathe";
        Kind = "skill";
        Summary = "A deep breath that restores 10 Vitality.";
        EnduranceCost = 20;
        Preparation = 0.5;
        Recovery = 1.0;
        WindUp = "draws a long breath";
        Target = "none";
        Effect("heal", 10);
        RankRow(2, "heal=16");
        RankRow(3, "heal=24");
    }

    public override string QuerySummaryAt(int rank) => $"A deep breath that restores {RankInt("heal", rank)} Vitality.";

    public override void Resolve(ObjectRef user, ObjectRef? target)
    {
        var healed = user.Call<int>("Heal", RankInt("heal", RankOf(user)));
        TellObject(user, $"You catch your second wind and recover {healed} Vitality.\n");
        if (Environment(user) is { } room) TellRoom(room, $"{user.Call<string>("QueryLabel")} catches their breath.\n", user);
    }
}
