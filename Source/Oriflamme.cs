using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace Cultist;

public sealed class OriflammeCommsProperties : CompProperties
{
    public OriflammeCommsProperties() => compClass = typeof(OriflammeCommsComp);
}

public sealed class OriflammeCommsComp : ThingComp
{
    public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn pawn)
    {
        if (Campaign.Current is not { } campaign || campaign.Stage < CampaignStage.Dreaming
            || !pawn.IsColonistPlayerControlled)
            yield break;

        CompPowerTrader power = parent.TryGetComp<CompPowerTrader>();
        if (power != null && !power.PowerOn)
        {
            yield return new FloatMenuOption("Cultist.Oriflamme.NoPower".Translate(), null);
            yield break;
        }

        yield return new FloatMenuOption(
            "Cultist.Oriflamme.CommsOption".Translate(),
            () => Find.WindowStack.Add(new OriflammeWindow(campaign, pawn)));
    }
}

public sealed class OriflammeOffer : IExposable
{
    public string DefName;
    public int CostSpintria;
    public bool Sold;
    public bool IsNamedFollowerLead;

    public void ExposeData()
    {
        Scribe_Values.Look(ref DefName, "defName");
        Scribe_Values.Look(ref CostSpintria, "costSpintria");
        Scribe_Values.Look(ref Sold, "sold");
        Scribe_Values.Look(ref IsNamedFollowerLead, "isLead");
    }
}

public sealed partial class Campaign
{
    private List<OriflammeOffer> oriflammeOffers = new();
    private int oriflammeRefreshTick = -1;
    internal CultPathDef OriflammeFocus;
    private HashSet<string> recruitedNamedFollowers = new();

    private void ExposeOriflamme()
    {
        Scribe_Collections.Look(ref oriflammeOffers, "oriflammeOffers", LookMode.Deep);
        Scribe_Values.Look(ref oriflammeRefreshTick, "oriflammeRefreshTick", -1);
        Scribe_Defs.Look(ref OriflammeFocus, "oriflammeFocus");
        Scribe_Collections.Look(ref recruitedNamedFollowers, "recruitedNamedFollowers", LookMode.Value);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
        {
            oriflammeOffers ??= new List<OriflammeOffer>();
            recruitedNamedFollowers ??= new HashSet<string>();
        }
    }

    internal IReadOnlyList<OriflammeOffer> GetOriflammeOffers()
    {
        int now = Find.TickManager.TicksGame;
        if (oriflammeOffers.Count == 0 || (oriflammeRefreshTick > 0 && now >= oriflammeRefreshTick))
            RefreshOriflammeStock(now);
        return oriflammeOffers;
    }

    internal int OriflammeRefreshDaysLeft()
    {
        if (oriflammeRefreshTick < 0) return 0;
        int rem = oriflammeRefreshTick - Find.TickManager.TicksGame;
        return rem <= 0 ? 0 : System.Math.Max(1, (rem + GenDate.TicksPerDay - 1) / GenDate.TicksPerDay);
    }

    private void RefreshOriflammeStock(int now)
    {
        oriflammeOffers.Clear();
        oriflammeRefreshTick = now + GenDate.TicksPerDay * 10;

        foreach (ThingDef book in SelectAuctionBooks())
        {
            oriflammeOffers.Add(new OriflammeOffer
            {
                DefName = book.defName,
                CostSpintria = book.BaseMarketValue >= 220f ? 3 : 2
            });
        }

        // 1 ritual tool from any of the 9 aspects (keeps exploration & market diverse)
        int toolTier = Rand.RangeInclusive(1, 3);
        Aspect toolAspect = (Aspect)Rand.Range(0, 9);
        ThingDef pickedToolDef = CultPathDef.ToolDefFor(toolAspect, toolTier, crackedIfLantern: toolTier >= 2);
        if (pickedToolDef != null)
        {
            oriflammeOffers.Add(new OriflammeOffer
            {
                DefName = pickedToolDef.defName,
                CostSpintria = toolTier == 3 ? 4 : 3
            });
        }

        // 1 untranslated codex
        oriflammeOffers.Add(new OriflammeOffer
        {
            DefName = "Cultist_AncientCodex",
            CostSpintria = 2
        });

        // 1 exploration rite script if any remain locked
        if (RandomLockedRiteScriptDef() is { } scriptDef)
        {
            oriflammeOffers.Add(new OriflammeOffer
            {
                DefName = scriptDef.defName,
                CostSpintria = 5
            });
        }

        // 1 Named Follower recruitment lead (if any remain unrecruited)
        CultistNamedFollowerDef lead = PickUnrecruitedNamedFollower();
        if (lead != null)
        {
            oriflammeOffers.Add(new OriflammeOffer
            {
                DefName = lead.defName,
                CostSpintria = 6,
                IsNamedFollowerLead = true
            });
        }
    }

    private IEnumerable<ThingDef> SelectAuctionBooks()
    {
        // A translated copy and its original tell the same story. Offer at most one of them.
        var editions = DefDatabase<ThingDef>.AllDefsListForReading
            .Where(def => def.tradeTags?.Contains("CultistBook") == true)
            .Select(def => (Book: def, Props: def.GetCompProperties<CultistBookProperties>()))
            .InRandomOrder().ToList();
        if (editions.Count == 0)
            yield break;
        var known = library.Select(book => book.GetCompProperties<CultistBookProperties>().readingKey).ToHashSet();
        var matching = editions.Where(e => OriflammeFocus == null ||
            (e.Props is { grantsLoreTier: > 0 } && e.Props.Readings.Contains(OriflammeFocus.aspect))).ToList();
        if (matching.Count == 0)
            matching = editions;
        var choice = matching.FirstOrDefault(e => !string.IsNullOrEmpty(e.Props?.readingKey)
            && !known.Contains(e.Props.readingKey));
        if (choice.Book == null)
            choice = matching[0];
        var offered = new HashSet<string> { choice.Props?.readingKey ?? choice.Book.defName };
        yield return choice.Book;
        foreach (var edition in editions)
        {
            if (!offered.Add(edition.Props?.readingKey ?? edition.Book.defName))
                continue;
            yield return edition.Book;
            if (offered.Count == 3)
                yield break;
        }
    }

    private CultistNamedFollowerDef PickUnrecruitedNamedFollower()
    {
        var all = DefDatabase<CultistNamedFollowerDef>.AllDefsListForReading
            .Where(f => !recruitedNamedFollowers.Contains(f.defName))
            .ToList();
        var matching = all.Where(f => f.affinity == ChurchAspect).ToList();
        if (matching.Count > 0)
            return matching.RandomElement();
        return all.Count > 0 ? all.RandomElement() : null;
    }

    internal int CountSpintriaOnMap(Map map)
    {
        if (map == null) return 0;
        ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("Cultist_Spintria");
        if (def == null) return 0;
        return map.listerThings.ThingsOfDef(def)
            .Where(t => t.Spawned && !t.IsForbidden(Faction.OfPlayer))
            .Sum(t => t.stackCount);
    }

    internal static bool TryConsumeSpintria(Map map, int amount)
    {
        if (map == null || amount <= 0) return false;
        ThingDef def = DefDatabase<ThingDef>.GetNamedSilentFail("Cultist_Spintria");
        if (def == null) return false;
        var stacks = map.listerThings.ThingsOfDef(def)
            .Where(t => t.Spawned && !t.IsForbidden(Faction.OfPlayer))
            .ToList();
        if (stacks.Sum(t => t.stackCount) < amount)
            return false;
        int left = amount;
        foreach (Thing stack in stacks)
        {
            int take = System.Math.Min(left, stack.stackCount);
            stack.SplitOff(take).Destroy();
            left -= take;
            if (left <= 0) break;
        }
        return true;
    }

    internal bool TryBuyOriflammeOffer(OriflammeOffer offer, Pawn buyer)
    {
        if (offer == null || offer.Sold || buyer is not { Spawned: true, IsColonistPlayerControlled: true }
            || !GetOriflammeOffers().Contains(offer))
            return false;
        ThingDef itemDef = offer.IsNamedFollowerLead ? null : DefDatabase<ThingDef>.GetNamedSilentFail(offer.DefName);
        if (offer.IsNamedFollowerLead
            ? recruitedNamedFollowers.Contains(offer.DefName)
                || DefDatabase<CultistNamedFollowerDef>.GetNamedSilentFail(offer.DefName) == null
            : itemDef == null)
            return false;
        if (!TryConsumeSpintria(buyer.Map, offer.CostSpintria))
        {
            Messages.Message("Cultist.Oriflamme.NeedSpintria".Translate(offer.CostSpintria),
                buyer, MessageTypeDefOf.RejectInput);
            return false;
        }

        offer.Sold = true;
        if (offer.IsNamedFollowerLead)
        {
            RecruitNamedFollower(offer.DefName, buyer.Map);
            return true;
        }

        Thing item = ThingMaker.MakeThing(itemDef);
        DropPodUtility.DropThingsNear(DropCellFinder.TradeDropSpot(buyer.Map), buyer.Map, new List<Thing> { item });
        PlayCultistSound("Cultist_Sfx_RiteComplete");
        Messages.Message("Cultist.Oriflamme.Bought".Translate(itemDef.LabelCap, offer.CostSpintria),
            buyer, MessageTypeDefOf.PositiveEvent);
        return true;
    }

    internal void RecruitNamedFollower(string followerDefName, Map map)
    {
        CultistNamedFollowerDef fDef = DefDatabase<CultistNamedFollowerDef>.GetNamedSilentFail(followerDefName);
        if (fDef == null || map == null)
            return;

        recruitedNamedFollowers.Add(fDef.defName);
        Pawn pawn = PawnGenerator.GeneratePawn(new PawnGenerationRequest(
            PawnKindDefOf.Colonist, Faction.OfPlayer, PawnGenerationContext.NonPlayer,
            forceGenerateNewPawn: true, allowDead: false, allowDowned: false,
            fixedGender: fDef.fixedGender != Gender.None ? fDef.fixedGender : (Gender?)null));
        pawn.Name = new NameSingle(fDef.label);
        if (fDef.appearanceHediff != null && pawn.health != null)
        {
            pawn.health.AddHediff(fDef.appearanceHediff);
            pawn.Drawer?.renderer?.SetAllGraphicsDirty();
        }
        if (church != null)
            pawn.ideo?.SetIdeo(church);
        aspects[pawn.GetUniqueLoadID()] = fDef.affinity;
        ranks[pawn.GetUniqueLoadID()] = 2; // Joins as Disciple (Rank 2)

        IntVec3 dropCell = DropCellFinder.TradeDropSpot(map);
        GenSpawn.Spawn(pawn, dropCell, map, WipeMode.Vanish);
        PlayCultistSound("Cultist_Sfx_RiteComplete");
        Find.LetterStack.ReceiveLetter(
            "Cultist.NamedFollower.JoinedTitle".Translate(fDef.label),
            "Cultist.NamedFollower.JoinedBody".Translate(fDef.label, ("Cultist.Aspect." + fDef.affinity).Translate(), fDef.description),
            LetterDefOf.PositiveEvent,
            pawn);
    }
}

public sealed class OriflammeWindow : Window
{
    public override bool CausesMessageBackground() => true;

    private sealed record Lot(OriflammeOffer Offer, Texture2D Icon, string Title, string Summary, string Tooltip);
    private readonly Campaign campaign;
    private readonly Pawn buyer;
    private readonly List<Lot> lots;
    private readonly CultistCatalogDef shop = CultistCatalogDef.BySourceId("locationauctionhouse");
    private Vector2 scroll;
    private float contentHeight;

    public OriflammeWindow(Campaign campaign, Pawn buyer)
    {
        this.campaign = campaign;
        this.buyer = buyer;
        lots = campaign.GetOriflammeOffers().Select(Describe).ToList();
        forcePause = true;
        doCloseX = true;
        doCloseButton = true;
        absorbInputAroundWindow = true;
    }

    public override Vector2 InitialSize => new(Mathf.Min(842f, UI.screenWidth - 24f),
        Mathf.Min(656f, UI.screenHeight - 24f));

    private Lot Describe(OriflammeOffer offer)
    {
        if (offer.IsNamedFollowerLead)
        {
            var follower = DefDatabase<CultistNamedFollowerDef>.GetNamedSilentFail(offer.DefName);
            if (follower != null)
            {
                string path = follower.iconPath ?? "Cultist/Icons/Aspect_" + follower.affinity;
                return new Lot(offer, ContentFinder<Texture2D>.Get(path),
                    "Cultist.Oriflamme.FollowerLeadTitle".Translate(follower.label),
                    "Cultist.Oriflamme.FollowerLeadDesc".Translate(("Cultist.Aspect." + follower.affinity).Translate()),
                    follower.description);
            }
        }
        var def = DefDatabase<ThingDef>.GetNamedSilentFail(offer.DefName);
        if (def == null)
            return new Lot(offer, null, offer.DefName, "", "");
        string text = def.description;
        if (def.GetCompProperties<CultistBookProperties>() is { } book)
        {
            text = book.StudySummary();
            if (!string.IsNullOrEmpty(book.readingKey))
            {
                bool known = campaign.Library.Any(t => t.GetCompProperties<CultistBookProperties>().readingKey == book.readingKey);
                text = (known ? "Cultist.Auction.Filed" : "Cultist.Auction.New").Translate() + " · " + text;
            }
        }
        else if (def.GetCompProperties<RitualMaterialProperties>() is { toolLight: > 0 } tool)
            text = "Cultist.Dreamwork.Tool".Translate(("Cultist.Aspect." + tool.aspect).Translate(), tool.toolLight);
        return new Lot(offer, def.uiIcon, def.LabelCap, text, def.description);
    }

    private void ChooseFocus()
    {
        var options = new List<FloatMenuOption>
        {
            new("Cultist.AnyAspect".Translate(), () => campaign.OriflammeFocus = null)
        };
        foreach (var path in DefDatabase<CultPathDef>.AllDefsListForReading.Where(p => p.playable))
            options.Add(new FloatMenuOption(("Cultist.Aspect." + path.aspect).Translate(),
                () => campaign.OriflammeFocus = path));
        Find.WindowStack.Add(new FloatMenu(options));
    }

    public override void DoWindowContents(Rect inRect)
    {
        if (Campaign.Current != campaign || buyer is not { Spawned: true, IsColonistPlayerControlled: true })
        {
            Close();
            return;
        }
        int owned = campaign.CountSpintriaOnMap(buyer.Map);
        GUI.DrawTexture(new Rect(0f, 0f, 60f, 60f), ContentFinder<Texture2D>.Get(shop.iconPath), ScaleMode.ScaleToFit);
        float left = Mathf.Min(265f, inRect.width * .38f);
        float headingWidth = inRect.width - left - 110f;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(72f, 0f, headingWidth, 32f), shop.LabelCap.ToString().Truncate(headingWidth));
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(72f, 34f, headingWidth, 26f),
            "Cultist.Auction.Account".Translate(owned, campaign.OriflammeRefreshDaysLeft()).ToString().Truncate(headingWidth));
        TooltipHandler.TipRegion(new Rect(0f, 0f, headingWidth + 72f, 60f), DreamTable.Flavour(shop));

        string focus = campaign.OriflammeFocus == null ? "Cultist.AnyAspect".Translate()
            : ("Cultist.Aspect." + campaign.OriflammeFocus.aspect).Translate();
        var focusButton = new Rect(inRect.width - left - 32f, 10f, left, 38f);
        TooltipHandler.TipRegion(focusButton, "Cultist.Auction.FocusTip".Translate());
        if (Widgets.ButtonText(focusButton, "Cultist.Auction.Focus".Translate(focus)))
            ChooseFocus();

        var list = new Rect(0f, 72f, inRect.width, inRect.height - 123f);
        var view = new Rect(0f, 0f, list.width - 18f, Mathf.Max(list.height, contentHeight));
        Widgets.BeginScrollView(list, ref scroll, view);
        float y = 0f;
        float width = view.width - 246f;
        foreach (var lot in lots)
        {
            float titleHeight = Text.CalcHeight(lot.Title, width);
            float height = Mathf.Max(84f, titleHeight + Text.CalcHeight(lot.Summary, width) + 22f);
            var card = new Rect(0f, y, view.width, height);
            if (card.yMax >= scroll.y && card.yMin <= scroll.y + list.height)
            {
                var offer = lot.Offer;
                Widgets.DrawBoxSolid(card, offer.Sold ? new Color(.10f, .10f, .11f) : new Color(.16f, .15f, .20f));
                if (lot.Icon != null)
                    GUI.DrawTexture(new Rect(9f, y + 9f, 66f, 66f), lot.Icon, ScaleMode.ScaleToFit);
                GUI.color = offer.Sold ? Color.gray : new Color(.95f, .83f, .56f);
                Widgets.Label(new Rect(88f, y + 8f, width, titleHeight), lot.Title);
                GUI.color = offer.Sold ? Color.gray : Color.white;
                Widgets.Label(new Rect(88f, y + 12f + titleHeight, width, height - titleHeight - 16f), lot.Summary);
                GUI.color = Color.white;
                TooltipHandler.TipRegion(new Rect(0f, y, 88f + width, height), lot.Tooltip);
                Rect button = new(view.width - 144f, y + (height - 36f) / 2f, 134f, 36f);
                if (offer.Sold)
                {
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(button, "Cultist.Oriflamme.Sold".Translate());
                    Text.Anchor = TextAnchor.UpperLeft;
                }
                else
                {
                    bool ready = lot.Icon != null && owned >= offer.CostSpintria;
                    if (!ready)
                    {
                        GUI.color = Color.gray;
                        if (owned < offer.CostSpintria)
                            TooltipHandler.TipRegion(button, "Cultist.Oriflamme.NeedSpintria".Translate(offer.CostSpintria));
                    }
                    if (Widgets.ButtonText(button, "Cultist.Oriflamme.BuyBtn".Translate(offer.CostSpintria), active: ready)
                        && ready && campaign.TryBuyOriflammeOffer(offer, buyer))
                        owned -= offer.CostSpintria;
                    GUI.color = Color.white;
                }
            }
            y += height + 7f;
        }
        contentHeight = y;
        Widgets.EndScrollView();
    }
}
