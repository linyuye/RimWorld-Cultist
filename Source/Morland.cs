using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace Cultist;

public sealed class MorlandDef : Def
{
    public int price;
    public int offerCount;
    public int refreshDays;
    public int orderIntervalHours;
    public List<ThingDef> stock = new();
    public List<ThingDef> partingGifts = new();

    internal static MorlandDef Shop => DefDatabase<MorlandDef>.GetNamed("Cultist_Morland");

    public override IEnumerable<string> ConfigErrors()
    {
        foreach (string error in base.ConfigErrors())
            yield return error;
        if (price <= 0 || offerCount <= 0 || refreshDays <= 0 || orderIntervalHours <= 0)
            yield return "Invalid book price, quantity or interval.";
        if (stock.Count == 0 || stock.Any(book => book?.GetCompProperties<CultistBookProperties>() == null))
            yield return "Morland's stock must contain readable books.";
        if (partingGifts.Count == 0 || partingGifts.Any(gift => gift?.GetCompProperties<RitualMaterialProperties>()?.loreTier != 2))
            yield return "Morland's parting gifts must be tier 2 lore.";
    }
}

public sealed partial class Campaign
{
    private List<ThingDef> morlandStock;
    private List<ThingDef> morlandOffers = new();
    private int morlandRefresh = -1;
    private int morlandNextOrder = -1;
    private List<ThingDef> library = new();
    private bool recoverOldBooks;

    internal IReadOnlyList<ThingDef> Library => library;
    internal int BooksLeft => morlandStock?.Count ?? MorlandDef.Shop.stock.Count;
    internal string HoursToRestock => HoursLeft(morlandRefresh, Find.TickManager.TicksGame);

    private void ExposeMorland()
    {
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            recoverOldBooks = Scribe.loader.curXmlParent["readingNotes"] == null;
        Scribe_Collections.Look(ref library, "readingNotes", LookMode.Def);
        Scribe_Collections.Look(ref morlandStock, "morlandStock", LookMode.Def);
        Scribe_Collections.Look(ref morlandOffers, "morlandOffers", LookMode.Def);
        Scribe_Values.Look(ref morlandRefresh, "morlandRefresh", -1);
        Scribe_Values.Look(ref morlandNextOrder, "morlandNextOrder", -1);
        if (Scribe.mode != LoadSaveMode.PostLoadInit)
            return;
        library ??= new List<ThingDef>();
        library.RemoveAll(book => string.IsNullOrEmpty(book?.GetCompProperties<CultistBookProperties>()?.readingKey));
        morlandStock?.RemoveAll(book => book == null);
        morlandOffers ??= new List<ThingDef>();
        morlandOffers.RemoveAll(book => book == null || morlandStock?.Contains(book) != true);
    }

    internal void ArchiveReading(ThingDef book)
    {
        string key = book.GetCompProperties<CultistBookProperties>()?.readingKey;
        if (!string.IsNullOrEmpty(key) && !library.Any(t => t.GetCompProperties<CultistBookProperties>().readingKey == key))
            library.Add(book);
    }

    private void RecoverReadingNotes()
    {
        if (!recoverOldBooks)
            return;
        recoverOldBooks = false;
        foreach (Map map in Find.Maps)
        {
            foreach (Thing item in map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver))
                RecoverReadBook(item);
            foreach (Pawn pawn in map.mapPawns.FreeColonistsSpawned)
                RecoverCarriedBooks(pawn);
        }
        foreach (var caravan in Find.WorldObjects.Caravans.Where(c => c.IsPlayerControlled))
            foreach (Pawn pawn in caravan.PawnsListForReading)
                RecoverCarriedBooks(pawn);
    }

    private void RecoverCarriedBooks(Pawn pawn)
    {
        if (pawn.inventory?.innerContainer != null)
            foreach (Thing thing in pawn.inventory.innerContainer)
                RecoverReadBook(thing);
        if (pawn.carryTracker?.CarriedThing is { } carried)
            RecoverReadBook(carried);
    }

    private void RecoverReadBook(Thing book)
    {
        if (book.TryGetComp<CultistBookComp>() is { HasBeenRead: true })
            ArchiveReading(book.def);
    }

    // Duplicates in the original deck are separate copies. Only the display
    // collapses duplicate titles, never the supply or the draw weights.
    internal IReadOnlyList<ThingDef> BooksOnOffer()
    {
        MorlandDef shop = MorlandDef.Shop;
        morlandStock ??= new List<ThingDef>(shop.stock);
        int now = Find.TickManager.TicksGame;
        if (now >= morlandRefresh)
        {
            morlandOffers.Clear();
            morlandRefresh = now + shop.refreshDays * GenDate.TicksPerDay;
        }
        if (morlandOffers.Count < shop.offerCount && morlandOffers.Count < morlandStock.Count)
        {
            var choices = morlandStock.Where(book => !morlandOffers.Contains(book)).ToList();
            while (choices.Count > 0 && morlandOffers.Count < shop.offerCount)
            {
                ThingDef chosen = choices.RandomElement();
                morlandOffers.Add(chosen);
                choices.RemoveAll(book => book == chosen);
            }
        }
        return morlandOffers;
    }

    internal TaggedString MorlandRequirement(Pawn buyer, Thing site)
    {
        if (!CanLeadRite(buyer) || buyer.Drafted || site is not { Spawned: true } || buyer.Map != site.Map
            || !site.Map.IsPlayerHome)
            return "Cultist.Morland.LeaderOnly".Translate();
        int now = Find.TickManager.TicksGame;
        if (now < morlandNextOrder)
            return "Cultist.Morland.Cooldown".Translate(HoursLeft(morlandNextOrder, now));
        if (CountSilverOnMap(buyer.Map) < MorlandDef.Shop.price)
            return "Cultist.PatronNeedSilver".Translate(MorlandDef.Shop.price);
        return TaggedString.Empty;
    }

    internal bool OrderMorlandBook(Pawn buyer, Thing site, ThingDef book)
    {
        if (!MorlandRequirement(buyer, site).NullOrEmpty() || !BooksOnOffer().Contains(book))
            return false;
        return AltarComp.OrderRite(buyer, site, AltarAction.OrderBook,
            details: new AltarRiteOrder { OrderedBook = book, StockExpiry = morlandRefresh });
    }

    private void FinishMorlandOrder(Pawn buyer, Thing site, ThingDef book, int expiry)
    {
        int now = Find.TickManager.TicksGame;
        if (book == null || expiry != morlandRefresh || now >= expiry || !morlandOffers.Contains(book)
            || morlandStock?.Contains(book) != true)
        {
            Messages.Message("Cultist.Morland.ListChanged".Translate(), site, MessageTypeDefOf.RejectInput);
            return;
        }
        var reason = MorlandRequirement(buyer, site);
        if (!reason.NullOrEmpty())
        {
            Messages.Message(reason, site, MessageTypeDefOf.RejectInput);
            return;
        }

        MorlandDef shop = MorlandDef.Shop;
        Thing delivery = ThingMaker.MakeThing(book);
        if (!GenPlace.TryPlaceThing(delivery, site.Position, site.Map, ThingPlaceMode.Near))
        {
            delivery.Destroy();
            Messages.Message("Cultist.Morland.NoRoom".Translate(), site, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!TryConsumeSilver(site.Map, shop.price))
        {
            delivery.Destroy();
            Messages.Message("Cultist.PatronNeedSilver".Translate(shop.price), site, MessageTypeDefOf.RejectInput);
            return;
        }
        morlandStock.Remove(book);
        morlandOffers.Remove(book);
        morlandNextOrder = now + shop.orderIntervalHours * GenDate.TicksPerHour;
        PlayCultistSound("Cultist_Sfx_BookRead");
        Messages.Message("Cultist.Morland.Arrived".Translate(book.LabelCap, shop.price), delivery,
            MessageTypeDefOf.PositiveEvent);
        if (BooksLeft > 0)
            return;

        var gift = shop.partingGifts.RandomElement().GetCompProperties<RitualMaterialProperties>();
        GrantLore(buyer, 1, gift.loreTier, gift.aspect);
        Find.LetterStack.ReceiveLetter("Cultist.Morland.Closed".Translate(),
            "Cultist.Morland.Farewell".Translate() + "\n\n" + "Cultist.Morland.Gift".Translate(
                CultPathDef.LoreDefFor(gift.aspect, gift.loreTier).LabelCap),
            LetterDefOf.PositiveEvent, delivery);
    }
}

public sealed class MorlandWindow : Window
{
    public override bool CausesMessageBackground() => true;

    private sealed record Row(ThingDef Book, string Body, float Heading, float Height, float Top);
    private readonly QuickSearchWidget search = new();
    private readonly List<Row> rows = new();
    private (bool Reading, float Width, string Query, int Count)? layout;
    private readonly Campaign campaign;
    private readonly Pawn buyer;
    private readonly Thing altar;
    private readonly IReadOnlyList<ThingDef> offers;
    private readonly MorlandDef shop = MorlandDef.Shop;
    private bool reading;
    private Vector2 scroll;
    private float contentHeight;

    public MorlandWindow(Campaign campaign, Pawn buyer, Thing altar)
    {
        this.campaign = campaign;
        this.buyer = buyer;
        this.altar = altar;
        offers = campaign.BooksOnOffer();
        reading = campaign.BooksLeft == 0 || buyer != campaign.Leader;
        forcePause = true;
        doCloseX = true;
        doCloseButton = true;
        absorbInputAroundWindow = true;
    }

    public override Vector2 InitialSize => new(Mathf.Min(850f, UI.screenWidth - 24f), Mathf.Min(620f, UI.screenHeight - 24f));

    public override void DoWindowContents(Rect rect)
    {
        if (Campaign.Current != campaign || !buyer.Spawned || !campaign.IsMember(buyer) || !altar.Spawned)
        {
            Close();
            return;
        }
        var shopCard = CultistCatalogDef.BySourceId(campaign.BooksLeft == 0 ? "locationbookdealer_exhausted" : "locationbookdealer");
        GUI.DrawTexture(new Rect(0f, 0f, 85f, 85f), ContentFinder<Texture2D>.Get(shopCard.iconPath), ScaleMode.ScaleToFit);
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(100f, 0f, rect.width - 135f, 32f), shopCard.LabelCap);
        Text.Font = GameFont.Small;
        string intro = campaign.BooksLeft == 0 ? shopCard.description : "Cultist.Morland.Intro".Translate();
        float introHeight = Mathf.Max(53f, Text.CalcHeight(intro, rect.width - 110f));
        Widgets.Label(new Rect(100f, 33f, rect.width - 110f, introHeight), intro);
        float y = 40f + introHeight;
        float tabWidth = Mathf.Min(188f, rect.width / 3f);
        PageButton(new Rect(0f, y, tabWidth, 32f), false, "Cultist.Morland.Stock".Translate(campaign.BooksLeft));
        PageButton(new Rect(tabWidth + 5f, y, tabWidth, 32f), true, "Cultist.Morland.Notes".Translate(campaign.Library.Count));
        if (reading)
        {
            float start = 2f * tabWidth + 18f;
            var field = new Rect(start, y + 2f, rect.width - start, QuickSearchWidget.WidgetHeight);
            search.OnGUI(field);
            TooltipHandler.TipRegion(field, "Cultist.Morland.Search".Translate());
        }
        else if (campaign.BooksLeft > 0)
        {
            Rect time = new(tabWidth * 2f + 18f, y + 5f, rect.width - tabWidth * 2f - 18f, 26f);
            Widgets.Label(time, "Cultist.Morland.Refresh".Translate(campaign.HoursToRestock).ToString().Truncate(time.width));
        }
        y += 43f;
        TaggedString problem = reading ? TaggedString.Empty : campaign.MorlandRequirement(buyer, altar);
        if (!reading && campaign.BooksLeft > 0)
        {
            string status = problem.NullOrEmpty()
                ? "Cultist.Morland.Terms".Translate(shop.orderIntervalHours) : problem;
            float h = Text.CalcHeight(status, rect.width);
            Widgets.Label(new Rect(0f, y, rect.width, h), status);
            y += h + 6f;
        }

        Rect list = new(0f, y, rect.width, rect.height - y - 46f);
        float width = list.width - 18f - (reading ? 100f : 245f);
        PrepareRows(width);
        Rect view = new(0f, 0f, list.width - 18f, Mathf.Max(list.height, contentHeight));
        Widgets.BeginScrollView(list, ref scroll, view);
        if (rows.Count == 0)
        {
            string empty = !reading ? "Cultist.Morland.SoldOut" :
                search.filter.Active ? "Cultist.Morland.NoMatches" : "Cultist.Morland.NoNotes";
            Widgets.Label(view, empty.Translate());
        }
        foreach (var (book, text, heading, height, top) in rows)
        {
            var row = new Rect(0f, top, view.width, height);
            if (row.yMax >= scroll.y && row.yMin <= scroll.y + list.height)
            {
                Widgets.DrawBoxSolid(row, new Color(0.13f, 0.15f, 0.17f));
                GUI.DrawTexture(new Rect(9f, top + 9f, 68f, 68f), book.uiIcon, ScaleMode.ScaleToFit);
                GUI.color = new Color(0.95f, 0.83f, 0.56f);
                Widgets.Label(new Rect(89f, top + 8f, width, heading), book.LabelCap);
                GUI.color = Color.white;
                Widgets.Label(new Rect(89f, top + 12f + heading, width, height - heading - 17f), text);
                TooltipHandler.TipRegion(new Rect(0f, top, width + 89f, height), book.description);
                if (!reading)
                {
                    var button = new Rect(row.xMax - 144f, top + (height - 35f) / 2f, 134f, 35f);
                    bool ready = problem.NullOrEmpty();
                    if (!ready)
                        GUI.color = Color.gray;
                    if (Widgets.ButtonText(button, "Cultist.Morland.Buy".Translate(shop.price), active: ready)
                        && ready && campaign.OrderMorlandBook(buyer, altar, book))
                        Close();
                    GUI.color = Color.white;
                }
            }
        }
        Widgets.EndScrollView();
    }

    private void PrepareRows(float width)
    {
        var books = reading ? campaign.Library : offers;
        var key = (reading, width, reading ? search.filter.Text : "", books.Count);
        if (layout == key)
            return;
        layout = key;
        scroll = Vector2.zero;
        rows.Clear();
        contentHeight = 0f;
        for (int i = 0; i < books.Count; i++)
        {
            var book = books[reading ? books.Count - 1 - i : i];
            var props = book.GetCompProperties<CultistBookProperties>();
            string text = reading ? props.readingKey.Translate() : props.StudySummary();
            if (reading && search.filter.Active && !search.filter.Matches(book.label) && !search.filter.Matches(text))
                continue;
            float heading = Text.CalcHeight(book.LabelCap, width);
            float height = Mathf.Max(88f, heading + Text.CalcHeight(text, width) + 22f);
            rows.Add(new Row(book, text, heading, height, contentHeight));
            contentHeight += height + 6f;
        }
        search.noResultsMatched = reading && search.filter.Active && rows.Count == 0;
    }

    private void PageButton(Rect rect, bool notes, string label)
    {
        if (Widgets.ButtonText(rect, label) && notes != reading)
        {
            reading = notes;
            if (!reading)
                search.Unfocus();
        }
        if (reading == notes)
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.yMax - 3f, rect.width, 3f), new Color(0.95f, 0.83f, 0.56f));
    }
}
