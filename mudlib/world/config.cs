// @inherit /std/world

/// <summary>
/// The world configuration of Legends of Hollowmere (docs/GAMES.md in the engine repository, "The world configuration"): the settings the
/// LesMudOS engine reads from the world. Every field not set here keeps the engine's default (/std/world).
/// </summary>
public class WorldConfig : World
{
    public override void Create()
    {
        GameName = "Legends of Hollowmere";
        WorldName = "Hollowmere";
        StartRoom = "/domains/hollow/village/square";
        RespawnRoom = "/domains/hollow/village/guest_rooms";
        RespawnText = "You wake in the Guest Rooms, bruised but alive. The healer's fee costs you {lost} gold.\n";
        Preload = new List<string> { "/domains/hollow/village/square", "/domains/hollow/village/guest_rooms" };
        Guidepost = "/world/guidepost";
        HallName = "Hall of Legends";
        Months = new[] { "Deepfrost", "Thawmoon", "Sowing", "Blossom", "Greentide", "Highsun", "Goldfields", "Harvest", "Leaf-fall", "Mistwane", "Firstfrost", "Longnight" };
        YearEnd = "the Turning";
        RenownTitles = new[] { "", "Local Hero", "Wanderer", "Champion", "Defender of Greenvale", "Voice of the People", "Hero of Hollowmere", "Living Legend", "The Mythic" };
        RenownSentences = new[]
        {
            "A stranger to the Vale.",
            "Known by sight to the folk of Vincent's Hollow.",
            "Recognized throughout Vincent's Hollow.",
            "Acclaimed across the length of Greenvale.",
            "Renowned on every road of Greenvale.",
            "Famous in every tavern from the Hollow to Oakenfell.",
            "A hero of Hollowmere, and the songs say so.",
            "A living legend of Hollowmere.",
            "A name all Hollowmere tells its children.",
        };
        LostPropertyText = "Harland, the innkeeper of the Hollowman's Rest, hands you a bundle: he kept your belongings safe while the village was in turmoil.\n";
        HelpRanks = "A rank is bought with gold from a trainer of your calling: in Vincent's Hollow for rank II (the loft, the shrine, the\n" +
                    "Strung Yew and the Practice Yard), at the Hall of Legends in Oakenfell for rank III and above. At a trainer,\n" +
                    "{cmd}ranks{/} shows what you can learn, the price and anything else a rank asks (Arcane Bolt II asks for ten goblins slain);\n";
        HelpLight = "  Harland sells torches and oil; the Rag Torch can be made ({cmd}help crafting{/}), and there is a free one by the Tavern Cellar stair.\n";
        LegacyQuestGivers = new Dictionary<string, string>
        {
            ["clear-the-cellar"] = "/domains/hollow/npc/rowan",
            ["overseers-orders"] = "/domains/hollow/npc/rowan",
            ["the-quiet-offering"] = "/domains/hollow/npc/sister_merewyn",
        };
    }
}
