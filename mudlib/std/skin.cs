// @inherit /std/material

/// <summary>
/// The skin of any creature: one object for every beast, its kind held as the item property "kind" ("wolf"), which is saved
/// with it like its quality and quantity ("/std/skin?p.kind=wolf&amp;q=2&amp;n=3"). Its name, value and material id
/// ("wolf_skin") come from the beast table under /crafting: adding a beast is one line there, with no file per creature.
/// Skins of two kinds never stack together, because their properties differ. A skin with no kind, or a kind the table does not
/// know, is a worthless scrap that no recipe accepts. Shops can stock one by record: AddStock("/std/skin?p.kind=rabbit", 4).
/// The table may give a beast's skin its own word (part: "hide", "pelt"): it is then "a deer hide", "Wolf Pelt", and still answers
/// to "skin" and "wolf skin", and its material id is still "wolf_skin". /std/blood and /std/meat are the same object for the
/// other two parts.
/// </summary>
public class Skin : Material
{
    /// <summary>"skin" here, "blood" in /std/blood: which column of the beast table this object reads.</summary>
    protected virtual string Part => "skin";

    /// <summary>"skin", "blood" or "meat", and nothing else: a tanner who deals in "wolf" would otherwise buy its meat.</summary>
    protected override List<string> TypeGoods() => new() { Part };

    public override void Create()
    {
        Describe();
    }

    protected override void StateChanged() => Describe();

    /// <summary>Set the names and value from the beast table for the current kind.</summary>
    protected void Describe()
    {
        var kind = QueryProperty("kind") ?? "";
        List<string>? info = null;
        if (kind != "")
        {
            try { info = LoadObject("/secure/crafting").Call<List<string>>("QueryBeast", kind); }
            catch (MudRuntimeException) { info = null; }
        }
        Ids.Clear();
        Ids.Add(Part);
        if (info == null || info.Count < 4 || (Part == "meat" && (info.Count < 7 || info[6] == "0")))
        {
            Name = "scrap of " + Part;
            ShortDesc = Part switch { "skin" => "a scrap of skin", "meat" => "a scrap of meat", _ => "a smear of blood" };
            Plural = Part switch { "skin" => "scraps of skin", "meat" => "scraps of meat", _ => "smears of blood" };
            LongDesc = "Whatever creature this came from, nothing can be made of it.";
            Value = 0;
            return;
        }
        var display = info[0];             // "Wolf"
        var lower = display.ToLowerInvariant();
        Value = int.TryParse(Part switch { "skin" => info[1], "meat" => info[5], _ => info[2] }, out var v) ? v : 0;
        Ids.Add(lower + " " + Part);
        Ids.Add(Part + " of " + lower);
        Ids.Add(kind + "_" + Part);
        if (Part == "skin")
        {
            var word = info.Count >= 8 && info[7] != "" ? info[7] : "skin"; // "hide", "pelt": the table's word for this beast's skin
            Name = display + " " + Cap(word);
            ShortDesc = (StartsWithVowel(lower) ? "an " : "a ") + lower + " " + word;
            Plural = lower + " " + word + "s";
            Ids.Add("hide");
            Ids.Add(word);
            Ids.Add(lower + " " + word);
            Ids.Add(lower + " skin");
            LongDesc = word switch
            {
                "pelt" => $"The pelt of {Article(lower)}, the fur still thick on it, rolled for carrying.",
                "hide" => $"The hide of {Article(lower)}, heavy and stiff, scraped and rolled for carrying.",
                _ => $"The skin of {Article(lower)}, scraped and rolled for carrying.",
            };
        }
        else if (Part == "meat")
        {
            Name = display + " Meat";
            ShortDesc = "a piece of " + lower + " meat";
            Plural = "pieces of " + lower + " meat";
            Ids.Add("piece");
            Ids.Add("piece of " + lower + " meat");
            Ids.Add("pieces of " + lower + " meat");
            LongDesc = $"A piece of raw {lower} meat, cut from the bone and wrapped in a dock leaf.";
        }
        else
        {
            Name = display + " Blood";
            ShortDesc = "a vial of " + lower + " blood";
            Plural = "vials of " + lower + " blood";
            Ids.Add("vial");
            Ids.Add("vial of " + lower + " blood");
            LongDesc = $"A stoppered glass vial of {lower} blood, dark and still.";
        }
    }

    private static bool StartsWithVowel(string word) => word.Length > 0 && "aeiou".IndexOf(word[0]) >= 0;

    private static string Article(string word) => (StartsWithVowel(word) ? "an " : "a ") + word;
}
