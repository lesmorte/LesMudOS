// @inherit /std/npc
// @use /std/item

/// <summary>
/// An NPC that sells from a stock list and buys items back at half their value (quality included). Adds the commands
/// browse, buy, sell and value for players in the room. Stock is unlimited. Rare stock is rolled when the shopkeeper is
/// made and again at each reset of its room. A stock entry may have a quality; its price is the listed price times the
/// quality's multiplier (/std/item). Stackable stock can be bought by the number ("buy 5 skins") and arrives as one stack.
/// A stock path may be a save record with properties, for generic items whose kind is a property: AddStock("/std/skin?p.kind=rabbit", 4).
///
/// A merchant with a trade (DealsIn) buys only what belongs to it, and puts what players sell it on a second-hand shelf for the
/// next customer (/secure/resale; docs/BUILDING.md, "A merchant's trade and second-hand shelf"). A shopkeeper that never calls
/// DealsIn buys anything of value and keeps nothing.
/// </summary>
public class Shopkeeper : Npc
{
    private sealed class Stock
    {
        public string Path = "";
        public int Price;
        public int Percent = 100;
        public int Quality = 1;
        public string Tier = ""; // the standing with the shop's faction it is kept for, or ""
        public ObjectRef? Sample; // kept inside the shopkeeper, to answer to names and to describe the goods
    }

    /// <summary>The most items one purchase may be for.</summary>
    private const int MaxPurchase = 1000;

    private readonly List<Stock> stock = new();

    /// <summary>Always on sale.</summary>
    protected void AddStock(string path, int price) => Add(path, price, 100, 1);

    /// <summary>Always on sale, at a quality (0 Poor to 5 Legendary). The price is for Common and is multiplied by the quality's multiplier.</summary>
    protected void AddStock(string path, int price, int quality) => Add(path, price, 100, quality);

    /// <summary>Always on sale, to those who stand at this tier ("trusted") or better with the shopkeeper's Faction. Others see it listed, and for whom.</summary>
    protected void AddStock(string path, int price, string tier)
    {
        Add(path, price, 100, 1);
        stock[^1].Tier = tier ?? "";
    }

    /// <summary>On sale only if a roll of percent succeeded when the shopkeeper was made or last restocked.</summary>
    protected void AddRareStock(string path, int price, int percent) => Add(path, price, percent, 1);

    private void Add(string path, int price, int percent, int quality)
    {
        var entry = new Stock { Path = path, Price = price, Percent = percent, Quality = Math.Clamp(quality, 0, 5) };
        stock.Add(entry);
        Roll(entry);
    }

    private void Roll(Stock entry)
    {
        var wanted = entry.Percent >= 100 || Random(100) < entry.Percent;
        if (wanted && entry.Sample is not { IsAlive: true })
        {
            entry.Sample = CloneStated(entry.Path); // a path, or a record with properties: "/std/skin?p.kind=rabbit"
            if (entry.Sample == null) return; // the item refused that state (Goblin Blood cannot be stocked)
            if (entry.Quality != 1) entry.Sample.Call("SetQuality", entry.Quality);
            MoveObject(entry.Sample, Self);
        }
        else if (!wanted && entry.Sample is { IsAlive: true } old)
        {
            old.Call("Vanish");
            entry.Sample = null;
        }
    }

    // ---- The trade and the second-hand shelf ----

    /// <summary>One entry of the second-hand shelf: the record /secure/resale holds, how many there are, and a sample to answer to names.</summary>
    private sealed class Used
    {
        public int Id;
        public string Record = "";
        public int Count;
        public ObjectRef Sample = null!;
    }

    private const string ResaleDaemon = "/secure/resale";

    private HashSet<string>? trade;                        // null: buys anything, keeps nothing
    private readonly HashSet<string> alsoDeals = new();    // single files, whatever their kind
    private readonly HashSet<string> neverDeals = new();
    private readonly List<Used> shelf = new();
    private int shelfVersion = -1;
    private int lastUsedId;

    /// <summary>What the merchant pays, as a share of an item's value. Kept to 0 to 1.</summary>
    protected double PaysFactor = 0.5;
    /// <summary>What a second-hand thing costs, as a share of its value. Never less than the merchant would pay the same customer for it.</summary>
    protected double ResaleFactor = 1.0;
    /// <summary>What the merchant says of a thing outside the trade. Empty: a plain line naming the trade.</summary>
    protected string NotMyTrade = "";

    /// <summary>
    /// The kinds of goods this merchant buys and sells on second-hand (Item.QueryGoodsKinds: "weapon", "armor", "food", "herb" ...;
    /// "*" is everything). With no kinds at all the merchant buys nothing but what AlsoDealsIn names.
    /// </summary>
    protected void DealsIn(params string[] kinds)
    {
        trade ??= new HashSet<string>();
        foreach (var kind in kinds) trade.Add(kind);
    }

    /// <summary>Deal in these single files too, whatever kind they are.</summary>
    protected void AlsoDealsIn(params string[] paths)
    {
        trade ??= new HashSet<string>();
        foreach (var path in paths) alsoDeals.Add(path);
    }

    /// <summary>Never deal in these files or kinds, even where DealsIn would take them.</summary>
    protected void NeverDealsIn(params string[] pathsOrKinds)
    {
        foreach (var name in pathsOrKinds) neverDeals.Add(name);
    }

    public bool IsShopkeeper() => true;

    /// <summary>The kinds dealt in, or null for a shopkeeper with no trade set (it buys anything).</summary>
    public List<string>? QueryDealsIn() => trade?.OrderBy(k => k, StringComparer.Ordinal).ToList();

    /// <summary>Would this merchant deal in the thing at all, its worth aside?</summary>
    public bool QueryDealsWith(ObjectRef item)
    {
        if (item == null || !item.IsAlive || item.Call<bool>("QueryNoMerchant")) return false;
        if (trade == null) return true;
        var kinds = item.Call<List<string>>("QueryGoodsKinds") ?? new List<string> { "misc" };
        if (neverDeals.Contains(item.ProgramPath) || kinds.Any(neverDeals.Contains)) return false;
        return alsoDeals.Contains(item.ProgramPath) || trade.Contains("*") || kinds.Any(trade.Contains);
    }

    private void RefuseTrade() => Write((NotMyTrade != "" ? NotMyTrade : $"{Name} shakes a head. \"I do not deal in that.\"") + "\n");

    // A merchant made in a workshop has no shelf, and no sandbox code ever looks at a real one.
    private bool KeepsShelf() => trade != null && Self.Domain == "" && RestrictedCaller() == null;

    /// <summary>Is this the same as something on sale here every day? Then it goes back among the ordinary stock, not on the shelf.</summary>
    private bool InStock(ObjectRef item) => stock.Any(s => s.Sample is { IsAlive: true } sample && sample.ProgramPath == item.ProgramPath && Single(sample) == Single(item));

    /// <summary>May a thing bought from this seller go on the shelf? Not what a wizard sells, nor what its file keeps off shelves.</summary>
    private bool MayShelve(ObjectRef item, ObjectRef seller)
        => KeepsShelf() && item.Domain == "" && seller.Call<int>("QueryWizLevel") < 1 && !item.Call<bool>("QueryNoResale") && !InStock(item);

    /// <summary>The save record of n of an item, for the shelf.</summary>
    private static string RecordOf(ObjectRef item, int n)
    {
        var parts = (item.Call<string>("QueryState") ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("n=")).ToList();
        if (n != 1) parts.Add("n=" + n);
        return parts.Count == 0 ? item.ProgramPath : item.ProgramPath + "?" + string.Join("&", parts);
    }

    private static int CountOf(string record, out string one)
    {
        var mark = record.IndexOf('?');
        one = record;
        if (mark < 0) return 1;
        var count = 1;
        var parts = new List<string>();
        foreach (var part in record.Substring(mark + 1).Split('&', StringSplitOptions.RemoveEmptyEntries))
            if (part.StartsWith("n=")) count = int.TryParse(part.Substring(2), out var n) ? Math.Max(1, n) : 1;
            else parts.Add(part);
        one = parts.Count == 0 ? record.Substring(0, mark) : record.Substring(0, mark) + "?" + string.Join("&", parts);
        return count;
    }

    /// <summary>Make the samples agree with the shelf /secure/resale keeps, and drop what has spoiled or no longer loads. Called by every shop command.</summary>
    private void SyncShelf()
    {
        if (!KeepsShelf()) return;
        var daemon = LoadObject(ResaleDaemon);
        foreach (var used in shelf)
            if (!used.Sample.IsAlive || used.Sample.Call<int>("QueryValue") < 1)
            {
                daemon.Call("Discard", used.Record, "");
                shelfVersion = -1;
            }
        var version = daemon.Call<int>("QueryVersion");
        if (version == shelfVersion) return;
        var old = shelf.ToList();
        shelf.Clear();
        foreach (var record in daemon.Call<List<string>>("QueryShelf") ?? new List<string>())
        {
            var count = CountOf(record, out var one);
            var same = old.FirstOrDefault(u => u.Sample.IsAlive && CountOf(u.Record, out var theirs) >= 1 && theirs == one);
            if (same != null)
            {
                old.Remove(same);
                same.Record = record;
                same.Count = count;
                shelf.Add(same);
                continue;
            }
            ObjectRef? sample = null;
            var why = "";
            try { sample = CloneStated(one); if (sample == null) why = "its state was refused"; }
            catch (MudRuntimeException e) { why = e.Message; }
            if (sample == null || sample.Call<int>("QueryValue") < 1)
            {
                sample?.Call("Vanish");
                daemon.Call("Discard", record, why);
                continue;
            }
            MoveObject(sample, Self);
            shelf.Add(new Used { Id = ++lastUsedId, Record = record, Count = count, Sample = sample });
        }
        foreach (var gone in old) if (gone.Sample.IsAlive) gone.Sample.Call("Vanish");
        shelfVersion = daemon.Call<int>("QueryVersion");
    }

    /// <summary>What this customer pays for one of a shelf entry: its value, changed by PayPct, and never less than they would be paid for it.</summary>
    private int UsedPrice(Used used, ObjectRef? buyer)
    {
        var value = used.Sample.Call<int>("QueryValue");
        var price = Math.Round(value * Math.Max(0, ResaleFactor) * (1 + PayPct(buyer) / 100), MidpointRounding.AwayFromZero);
        var offer = Math.Ceiling(value * Pays * (1 + TradeMod(buyer, "shop_sell_pct") / 100));
        return (int)Math.Clamp(Math.Max(price, offer), 1, int.MaxValue);
    }

    private double Pays => Math.Clamp(PaysFactor, 0, 1);

    /// <summary>"second-hand sword" to "sword"; false, and the text as it was, without those words.</summary>
    private static bool SecondHand(string name, out string bare)
    {
        foreach (var word in new[] { "second-hand ", "secondhand ", "second hand ", "used " })
            if (name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) { bare = name.Substring(word.Length).Trim(); return bare != ""; }
        bare = name;
        return false;
    }

    /// <summary>The shelf entry that answers to a name. "sword 2" counts on from the ordinary stock, in the order browse lists them, unless only is set.</summary>
    private Used? FindUsed(string name, bool only)
    {
        var id = name.ToLowerInvariant();
        var first = shelf.FirstOrDefault(u => u.Sample.IsAlive && u.Sample.Call<bool>("Id", id));
        if (first != null) return first;
        var position = SplitOrdinal(id, out var bare);
        if (position == 0) return null;
        if (!only) position -= stock.Count(s => s.Sample is { IsAlive: true } sample && sample.Call<bool>("Id", bare));
        var same = shelf.Where(u => u.Sample.IsAlive && u.Sample.Call<bool>("Id", bare)).ToList();
        return position >= 1 && position <= same.Count ? same[position - 1] : null;
    }

    /// <summary>The price of one item of a stock entry: the listed price, times the quality multiplier for quality other than Common.</summary>
    private static int ListPrice(Stock entry) => entry.Quality == 1 ? entry.Price : Math.Max(1, (int)Math.Round(entry.Price * Item.QualityMultipliers[entry.Quality], MidpointRounding.AwayFromZero));

    /// <summary>A customer's trait mod as a percentage, kept to -50 to 100: shop_pay_pct changes what they pay, shop_sell_pct what the shop pays them.</summary>
    private static double TradeMod(ObjectRef? who, string key) => who == null || !who.IsAlive ? 0 : Math.Clamp(who.Call<double>("QueryMod", key), -50, 100);

    /// <summary>What a customer pays more or less, in percent: their trait mod, and what the shop's faction thinks of them. Kept to -50 to 100 together.</summary>
    private double PayPct(ObjectRef? who)
    {
        var pct = TradeMod(who, "shop_pay_pct");
        if (Faction == "" || who == null || !who.IsAlive) return pct;
        try { pct += LoadObject("/secure/factions").Call<int>("QueryTradePercent", who.Call<string>("QueryName") ?? "", Faction); }
        catch (MudRuntimeException) { }
        return Math.Clamp(pct, -50, 100);
    }

    /// <summary>What the shopkeeper says to a character their faction is Hostile to.</summary>
    protected string ShunLine = "I do not trade with you. You know why.";

    /// <summary>A character the shop's faction is Hostile to is not served: says so and returns true.</summary>
    private bool TurnsAway(ObjectRef? who)
    {
        if (Faction == "" || who == null) return false;
        try { if (!LoadObject("/secure/factions").Call<bool>("QueryShunned", who.Call<string>("QueryName") ?? "", Faction)) return false; }
        catch (MudRuntimeException) { return false; }
        TellObject(who, Speech(ShunLine) + "\n");
        return true;
    }

    /// <summary>"Trusted with the Anvil Company" for an entry kept for better friends than this customer, else "".</summary>
    private string KeptFor(Stock entry, ObjectRef? who)
        => entry.Tier == "" || (who != null && StandsAt(who, Faction, entry.Tier)) ? "" : LoadObject("/secure/factions").Call<string>("RequirementText", who?.Call<string>("QueryName") ?? "", Faction, entry.Tier) ?? "";

    /// <summary>What this customer pays for one of an entry: its price, changed by PayPct (-10 is a tenth cheaper), at least 1.</summary>
    private int UnitPrice(Stock entry, ObjectRef? buyer)
    {
        var price = ListPrice(entry);
        var pct = PayPct(buyer);
        return pct == 0 ? price : Math.Max(1, (int)Math.Round(price * (1 + pct / 100), MidpointRounding.AwayFromZero));
    }
    public override void OnReset()
    {
        foreach (var entry in stock)
            if (entry.Percent < 100)
            {
                if (entry.Sample is { IsAlive: true } old) old.Call("Vanish");
                entry.Sample = null;
                Roll(entry);
            }
    }

    public override void OnDestruct()
    {
        foreach (var entry in stock)
            if (entry.Sample is { IsAlive: true } sample) sample.Call("Vanish");
        foreach (var used in shelf)
            if (used.Sample.IsAlive) used.Sample.Call("Vanish");
    }

    /// <summary>What happens when a purchase of one has been paid for. Return false to refuse (the buyer is refunded).</summary>
    protected virtual bool OnBuy(ObjectRef buyer, string path) => CreateIn(path, 1, StockQuality(path), buyer) != null;

    /// <summary>What happens when a purchase of several of a stackable item has been paid for: one stack. Return false to refuse (the buyer is refunded).</summary>
    protected virtual bool OnBuyStack(ObjectRef buyer, string path, int count) => CreateIn(path, count, StockQuality(path), buyer) != null;

    /// <summary>The quality of the stock entry being bought (several entries may sell one file at different qualities).</summary>
    private int StockQuality(string path) => buying != null && buying.Path == path ? buying.Quality : stock.FirstOrDefault(s => s.Path == path)?.Quality ?? 1;

    private Stock? buying;

    // A buyer told that a piece is not for their calling may buy it by saying so again within two minutes (name -> file and deadline).
    private readonly Dictionary<string, (string path, long until)> warned = new();

    protected override void Noticed(ObjectRef other)
    {
        base.Noticed(other);
        if (!Interactive(other) || stock.Count == 0) return; // a trainer with nothing to sell is not a shop
        AddAction("browse", CmdBrowse);
        AddAction("buy", CmdBuy);
        AddAction("sell", CmdSell);
        AddAction("value", CmdValue);
        AddAction("price", CmdValue);   // the same question in the word players reach for first
    }

    /// <summary>In the dark you cannot see the goods (docs/specs/light.md, section 5): says so and returns true.</summary>
    protected bool TooDark()
    {
        var player = ThisPlayer();
        if (player == null || Environment(player) is not { } room || room.Call<string>("QueryLightState") != "dark") return false;
        TellObject(player, "It is too dark to see the goods.\n");
        return true;
    }

    private Stock? Find(string name)
    {
        var id = name.ToLowerInvariant();
        var first = stock.FirstOrDefault(s => s.Sample is { IsAlive: true } sample && sample.Call<bool>("Id", id));
        if (first != null) return first;
        // "buy sword 2": the second thing for sale that answers to "sword", in the order browse lists them.
        var position = SplitOrdinal(id, out var bare);
        if (position == 0) return null;
        var same = stock.Where(s => s.Sample is { IsAlive: true } sample && sample.Call<bool>("Id", bare)).ToList();
        return position <= same.Count ? same[position - 1] : null;
    }

    /// <summary>May this character use the shop at all? A shop of a hidden class answers only its holders; anyone else gets the unknown-command answer (the verb returns false).</summary>
    protected virtual bool SellsTo(ObjectRef who) => true;

    private bool CmdBrowse(string args)
    {
        if (ThisPlayer() is { } looker && !SellsTo(looker)) return false;
        if (TooDark() || TurnsAway(ThisPlayer())) return true;
        SyncShelf();
        var header = $"{Name} has these for sale:";
        var text = new StringBuilder(header + "\n");
        var options = new List<Dictionary<string, object?>>();
        var picker = LoadObject("/secure/picker");
        var player = ThisPlayer();

        void Offer(string id, ObjectRef sample, int count, int price, string mark)
        {
            // Padded by the width of the visible text, so markup in a name cannot shift the prices.
            var item = Cap(ListName(sample.Call<string>("Short") ?? "something", count));
            // The short phrase of its tags ("slashing sword") and the calling note ("Mages and Priests only": nobody should buy what they cannot wear).
            var tag = string.Join("; ", new[] { sample.Call<string>("QueryTagSummary") ?? "", sample.Call<string>("QueryCallingTag") ?? "", mark }.Where(x => x != ""));
            var line = $"{price,5} gold{(tag == "" ? "" : "  (" + tag + ")")}";
            text.Append($"  {item}{new string(' ', Math.Max(0, 32 - Markup(item, false).Length))}{line}\n");
            // A piece the customer's calling bars is said so in what the purchase costs: confirming it is the second asking that buy would want.
            var barred = player?.Call<string>("QueryCallingRefusal", sample);
            var cost = $"It costs {price} gold" + (string.IsNullOrEmpty(barred) ? "" : ". " + barred + " No gold is taken until you confirm");
            options.Add(picker.Call<Dictionary<string, object?>>("MakeOption", id, item, line, sample.Call<string>("Long") ?? "", true, cost)!);
        }

        for (var i = 0; i < stock.Count; i++)
            if (stock[i].Sample is { IsAlive: true } sample) Offer(i.ToString(), sample, 1, UnitPrice(stock[i], player), KeptFor(stock[i], player));
        if (shelf.Count > 0) text.Append("Second-hand:\n");
        foreach (var used in shelf) Offer("used " + used.Id, used.Sample, used.Count, UsedPrice(used, player), "second-hand");
        // Through the picker: a number buys that thing, as "buy NAME" does. A customer it cannot be offered to (or a stock too long for it) gets the plain list.
        if (player != null && options.Count > 0 && picker.Call<bool>("Open", player, header, options, nameof(PickedStock), Environment(player), $"{Name} stops waiting for you to choose."))
            return true;
        Write(text.ToString());
        return true;
    }

    /// <summary>What the picker runs when a number of the browse list is confirmed: the purchase of one, as "buy NAME" makes it. True when bought.</summary>
    public bool PickedStock(ObjectRef player, string id)
    {
        var from = PreviousObject();
        if (from == null || from.IsClone || from.Domain != "" || from.ProgramPath != "/secure/picker" || player == null || player != ThisPlayer()) return false;
        if (!SellsTo(player) || TooDark() || TurnsAway(player)) return false;
        SyncShelf();
        if (id != null && id.StartsWith("used "))
        {
            if (int.TryParse(id.Substring(5), out var number) && shelf.FirstOrDefault(u => u.Id == number) is { } used) return BuyUsed(player, used, 1, "", true);
            Write("That is no longer for sale.\n");
            return false;
        }
        if (!int.TryParse(id, out var index) || index < 0 || index >= stock.Count || stock[index].Sample is not { IsAlive: true })
        {
            Write("That is no longer for sale.\n");
            return false;
        }
        return BuyEntry(player, stock[index], 1, "", true);
    }

    private bool CmdBuy(string args)
    {
        if (ThisPlayer() is { } customer && !SellsTo(customer)) return false;
        if (TooDark() || TurnsAway(ThisPlayer())) return true;
        if (args == "" || !ParseAmount(args, out var count, out var all, out var noun) || all) { NotifyFail("Buy what?"); return false; }
        SyncShelf();
        var buyer = ThisPlayer();
        var only = SecondHand(noun, out var bare);
        var entry = Find(noun);
        if (buyer != null && (only || entry == null) && FindUsed(only ? bare : noun, only) is { } used) { BuyUsed(buyer, used, count, args, false); return true; }
        if (entry == null || buyer == null) { Write($"{Name} does not sell '{Esc(args)}'. Try {{cmd}}browse{{/}}.\n"); return true; }
        BuyEntry(buyer, entry, count, args, false);
        return true;
    }

    /// <summary>
    /// The purchase of count of a stock entry, whether typed ("buy NAME") or chosen from the browse list. True if it was bought. confirmed: the buyer
    /// has already been told what the purchase is (a calling that bars the piece included), so it is not asked again.
    /// </summary>
    private bool BuyEntry(ObjectRef buyer, Stock entry, int count, string args, bool confirmed)
    {
        var sample = entry.Sample!;
        if (count > 1 && !sample.Call<bool>("QueryStackable")) { Write("You can buy that only one at a time.\n"); return false; }
        if (KeptFor(entry, buyer) is { Length: > 0 } friends) { Write($"{Name} shakes a head. That is kept for those who are {friends}.\n"); return false; }
        if (count > MaxPurchase) { Write($"{Name} cannot sell more than {MaxPurchase} at once.\n"); return false; }
        var total = (long)UnitPrice(entry, buyer) * count;
        if (!confirmed && AskAgain(buyer, sample, entry.Path, args)) return false;
        if (total > int.MaxValue || !buyer.Call<bool>("AddGold", -(int)total))
        {
            Write(count == 1 ? $"You cannot afford that. It costs {total} gold.\n" : $"You cannot afford that. {count} cost {total} gold.\n");
            return false;
        }
        var what = count == 1 ? sample.Call<string>("Short") : sample.Call<string>("DescribeCount", count) ?? sample.Call<string>("Short");
        bool bought;
        buying = entry;
        try { bought = count == 1 ? OnBuy(buyer, entry.Path) : OnBuyStack(buyer, entry.Path, count); }
        finally { buying = null; }
        if (!bought)
        {
            buyer.Call("AddGold", (int)total);
            return false;
        }
        buyer.Call("RestDisturbed", "buy");
        Write($"You buy {what} for {total} gold.\n");
        Say($"{buyer.Call<string>("QueryName")} buys {what} from {Name}.\n");
        return true;
    }

    /// <summary>
    /// A piece the buyer's calling bars: say so before taking any gold, and sell it only when asked a second time. True if they have only now been told.
    /// </summary>
    private bool AskAgain(ObjectRef buyer, ObjectRef sample, string path, string args)
    {
        if (buyer.Call<string>("QueryCallingRefusal", sample) is not { } barred) return false;
        var who = buyer.Call<string>("QueryName") ?? "";
        if (warned.TryGetValue(who, out var told) && told.path == path && told.until >= TimeMs())
        {
            warned.Remove(who);
            return false;
        }
        if (warned.Count > 200) warned.Clear();
        warned[who] = (path, TimeMs() + 120000);
        Write($"{barred} No gold has been taken. Say {{cmd}}buy {Esc(args)}{{/}} again if you want it anyway.\n");
        return true;
    }

    /// <summary>
    /// The purchase of count of a second-hand entry. The goods are made first, then paid for, then taken off the saved shelf, and only then handed
    /// over and the buyer saved: a driver killed on the way can lose the thing, never make a second one of it.
    /// </summary>
    private bool BuyUsed(ObjectRef buyer, Used used, int count, string args, bool confirmed)
    {
        var sample = used.Sample;
        var stacks = sample.Call<bool>("QueryStackable");
        if (count > 1 && !stacks) { Write("You can buy that only one at a time.\n"); return false; }
        if (count > used.Count) { Write($"{Name} has only {used.Count} of those second-hand.\n"); return false; }
        if (!confirmed && AskAgain(buyer, sample, used.Record, args)) return false;
        var total = (long)UsedPrice(used, buyer) * count;
        CountOf(used.Record, out var one);
        ObjectRef? goods;
        try { goods = CloneStated(one); }
        catch (MudRuntimeException) { goods = null; }
        if (goods == null || (count > 1 && !goods.Call<bool>("SetQuantity", count)))
        {
            goods?.Call("Vanish");
            Write("That is no longer for sale.\n");
            return false;
        }
        if (total > int.MaxValue || !buyer.Call<bool>("AddGold", -(int)total))
        {
            goods.Call("Vanish");
            Write(count == 1 ? $"You cannot afford that. It costs {total} gold.\n" : $"You cannot afford that. {count} cost {total} gold.\n");
            return false;
        }
        var taken = false;
        try { taken = LoadObject(ResaleDaemon).Call<bool>("Take", used.Record, count); }
        finally
        {
            if (!taken) // refused, or the shelf could not be saved: nothing changes hands
            {
                goods.Call("Vanish");
                buyer.Call("AddGold", (int)total);
            }
        }
        if (!taken) { Write("That is no longer for sale.\n"); return false; }
        var what = goods.Call<string>("Short");
        MoveObject(goods, buyer);
        goods.Call("Settle");
        buyer.Call("SaveAfterFind");
        buyer.Call("RestDisturbed", "buy");
        Write($"You buy {what} second-hand for {total} gold.\n");
        Say($"{buyer.Call<string>("QueryName")} buys {what} from {Name}.\n");
        SyncShelf();
        return true;
    }

    /// <summary>What a shopkeeper pays for n of a stack: half (PaysFactor) the value of the whole lot, rounded down. So eleven skins worth 1
    /// gold each fetch 5 gold, though one alone fetches nothing. Never more than buying them costs, so there is no loop in it.</summary>
    private long StackOffer(ObjectRef item, int n, ObjectRef? seller)
    {
        if (item.Call<bool>("QueryQuestItem")) return 0;
        var pct = TradeMod(seller, "shop_sell_pct"); // a trait that makes the shop pay more (or less) for what the customer sells
        return (long)Math.Floor((double)item.Call<int>("QueryValue") * Math.Max(0, n) * Pays * (1 + pct / 100));
    }

    private bool CmdSell(string args)
    {
        if (ThisPlayer() is { } vendor && !SellsTo(vendor)) return false;
        if (TooDark() || TurnsAway(ThisPlayer())) return true;
        var seller = ThisPlayer();
        if (args == "" || seller == null || !ParseAmount(args, out var count, out var all, out var noun)) { NotifyFail("Sell what?"); return false; }
        List<ObjectRef> found;
        if (!all && count == 1) found = Present(noun.ToLowerInvariant(), seller) is { } one ? new List<ObjectRef> { one } : new List<ObjectRef>();
        else found = Matching(seller, noun).Where(o => !(all && seller.Call<bool>("IsEquipped", o))).ToList();
        if (found.Count == 0) { NotifyFail("Sell what?"); return false; }
        SyncShelf();
        if (found.Any(o => o.Call<bool>("QueryQuestItem")) && !all) { Write($"{Name} will not buy that; it is too important.\n"); return true; }
        found = found.Where(o => !o.Call<bool>("QueryQuestItem")).ToList();
        var dealt = found.Where(QueryDealsWith).ToList();
        var others = found.Count - dealt.Count;
        if (dealt.Count == 0 && others > 0) { RefuseTrade(); return true; }
        found = dealt.Where(o => o.Call<int>("QueryValue") >= 1).ToList();
        if (found.Count == 0) { Write($"{Name} shrugs. \"That is not worth anything to me.\"\n"); return true; }
        var have = found.Sum(QuantityOf);
        if (!all && have < count) { Write($"You have only {have} that {Name} would buy.\n"); return true; }
        var left = all ? int.MaxValue : count;
        // One line per kind of thing sold: "a rusty sword (x3)" for three, not three lines.
        var order = new List<string>();
        var sold = new Dictionary<string, (string single, int n, long price)>();
        var kept = new List<string>(); // the records that go on the second-hand shelf
        foreach (var item in found)
        {
            if (left <= 0) break;
            var n = Math.Min(left, QuantityOf(item));
            left -= n;
            var key = SameKey(item);
            var single = Single(item);
            var price = StackOffer(item, n, seller);
            if (price < 1) { Write($"{Name} will not pay for {ListName(single, n)}: bring more and they are worth something by the lot.\n"); continue; }
            var part = n >= QuantityOf(item) ? item : item.Call<ObjectRef>("Split", n);
            if (part == null) continue;
            var record = MayShelve(part, seller) ? RecordOf(part, n) : "";
            part.Call("Vanish");
            if (part.IsAlive) continue; // not gone, so not paid for
            if (record != "") kept.Add(record);
            seller.Call("AddGold", (int)Math.Min(price, int.MaxValue));
            if (!sold.TryGetValue(key, out var g)) { g = (single, 0, 0); order.Add(key); }
            sold[key] = (g.single, g.n + n, g.price + price);
        }
        if (order.Count > 0) seller.Call("RestDisturbed", "sell");
        foreach (var key in order)
            Write($"You sell {ListName(sold[key].single, sold[key].n)} to {Name} for {sold[key].price} gold.\n");
        if (all && others > 0 && order.Count > 0) Write($"{Name} does not deal in the rest.\n");
        if (kept.Count > 0)
        {
            // The seller reaches disk without the goods before the shelf reaches it with them (/secure/resale, "Order of writes").
            seller.Call("SaveAfterFind");
            try { LoadObject(ResaleDaemon).Call("Put", kept); }
            catch (MudRuntimeException) { } // the shelf could not be saved (the driver logged why): the sale stands, and nothing is kept
        }
        return true;
    }

    private bool CmdValue(string args)
    {
        if (ThisPlayer() is { } valuer && !SellsTo(valuer)) return false;
        if (TooDark() || TurnsAway(ThisPlayer())) return true;
        var asker = ThisPlayer();
        SyncShelf();
        var item = args == "" || asker == null ? null : Present(args, asker);
        if (item != null)
        {
            if (!item.Call<bool>("QueryQuestItem") && !QueryDealsWith(item)) { RefuseTrade(); return true; }
            var n = QuantityOf(item);
            var unit = item.Call<bool>("QueryQuestItem") ? 0 : item.Call<int>("QueryValue");
            var total = StackOffer(item, n, asker);
            Write(unit < 1 ? $"{Name} would not buy {Single(item)} at any number: it is worth nothing here.\n"
                : total < 1 ? $"{Name} would pay nothing for {Single(item)} alone, but {(Pays == 0.5 ? "1 gold for every two" : "something for a lot of them")}.\n"
                : n == 1 ? $"{Name} would pay {total} gold for {item.Call<string>("Short")}.\n"
                : Pays == 0.5 && unit % 2 == 0 && TradeMod(asker, "shop_sell_pct") == 0 ? $"{Name} would pay {unit / 2} gold each for {item.Call<string>("Short")}, {total} gold in all.\n"
                : $"{Name} would pay {total} gold for {item.Call<string>("Short")} as a lot.\n");
            return true;
        }
        var only = SecondHand(args, out var bare);
        var entry = args == "" ? null : Find(args);
        if ((only || entry == null) && args != "" && FindUsed(only ? bare : args, only) is { } used)
        {
            Write($"{Cap(used.Sample.Call<string>("Short") ?? "It")} costs {UsedPrice(used, asker)} gold here, second-hand.\n");
            return true;
        }
        if (entry == null) { NotifyFail("Value what?"); return false; }
        Write($"{Cap(entry.Sample!.Call<string>("Short") ?? "It")} costs {UnitPrice(entry, asker)} gold here.\n");
        return true;
    }
}
