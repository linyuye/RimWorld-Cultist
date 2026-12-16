using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace Cultist;

public sealed class DreamSchool
{
    public Aspect aspect;
    public Aspect? subvertTo;
    public ThingDef masterpiece;
}

public sealed class DreamworkDef : Def
{
    public ThingDef canvas;
    public ThingDef galleryReward;
    public ThingDef fabric;
    public int canvasCost;
    public int masterpieceCost;
    public int artisticSkill;
    public int masterpiecePower;
    public float canvasNotoriety;
    public float masterpieceNotoriety;
    public int studyTicks;
    public int canvasTicks;
    public int masterpieceTicks;
    public int bureauWarningHours;
    public List<DreamSchool> schools = new();
    public List<DreamCardMapping> rewards = new();

    internal static DreamworkDef Rules => DefDatabase<DreamworkDef>.GetNamed("Cultist_Dreamwork");
    internal DreamSchool School(Aspect aspect) => schools.Find(s => s.aspect == aspect);

    public override IEnumerable<string> ConfigErrors()
    {
        foreach (string error in base.ConfigErrors())
            yield return error;
        if (canvas == null || fabric == null || galleryReward == null || canvasCost <= 0 || masterpieceCost <= 0
            || studyTicks <= 0 || canvasTicks <= 0 || masterpieceTicks <= 0 || bureauWarningHours <= 0)
            yield return "Dreamwork needs valid materials, costs and durations.";
        if (schools.Select(s => s.aspect).Distinct().Count() != schools.Count)
            yield return "Each painting school must have a distinct Aspect.";
        foreach (DreamReward reward in Enum.GetValues<DreamReward>())
            if (rewards.Count(entry => entry.reward == reward) != 1)
                yield return "Expected a single outcome for " + reward;
        foreach (DreamSchool school in schools)
        {
            var tool = school.masterpiece?.GetCompProperties<RitualMaterialProperties>();
            if (tool == null || tool.aspect != school.aspect || tool.toolLight <= 0)
                yield return "Missing or mismatched ritual painting for " + school.aspect;
        }
    }
}

internal enum DreamworkKind
{
    Combine, Intensify, Subvert, PaintInfluence, PaintFear, PaintFascination, Masterpiece, Recall, Distract
}

// The altar job already reserves the actual books, cloth and paintings. The expiry
// stamps identify the other, per-pawn inputs even after saving mid-rite.
internal sealed class DreamworkOrder : IExposable
{
    internal DreamworkKind Kind;
    internal Aspect Destination;
    private int tokenExpiry = -1;

    public DreamworkOrder() { }

    internal DreamworkOrder(DreamworkKind kind, PersonalDream dream, DreamInfluence input,
        Aspect destination, int investigationDeadline)
    {
        Kind = kind;
        Destination = destination;
        tokenExpiry = kind switch
        {
            DreamworkKind.Combine => MatchingTwin(dream, input)?.Expires ?? -1,
            DreamworkKind.Intensify or DreamworkKind.Subvert => Oldest(dream?.Memory),
            DreamworkKind.PaintFear => Oldest(dream?.Fear),
            DreamworkKind.PaintFascination => Oldest(dream?.Fascination),
            DreamworkKind.Distract => investigationDeadline,
            _ => -1
        };
    }

    private static int Oldest(List<int> expiries) => expiries is { Count: > 0 } ? expiries.Min() : -1;

    private static DreamInfluence MatchingTwin(PersonalDream dream, DreamInfluence input) =>
        dream?.Influences.Where(other => other != input && other.Affinity == input.Affinity
                && other.Strength == input.Strength && other.Expires > Find.TickManager.TicksGame)
            .OrderBy(other => other.Expires).FirstOrDefault();

    public void ExposeData()
    {
        Scribe_Values.Look(ref Kind, "kind");
        Scribe_Values.Look(ref Destination, "destination");
        Scribe_Values.Look(ref tokenExpiry, "tokenExpiry", -1);
    }

    internal bool IsStudy => Kind is DreamworkKind.Combine or DreamworkKind.Intensify or DreamworkKind.Subvert;
    internal bool UsesCanvas => Kind is DreamworkKind.Recall or DreamworkKind.Distract;
    internal int FabricCost => Kind switch
    {
        DreamworkKind.PaintFear or DreamworkKind.PaintFascination or DreamworkKind.PaintInfluence => DreamworkDef.Rules.canvasCost,
        DreamworkKind.Masterpiece => DreamworkDef.Rules.masterpieceCost,
        _ => 0
    };

    internal static int NextStrength(DreamInfluence input)
    {
        var steps = InfluenceDecayDef.ForAspect(input.Affinity)?.tiers;
        int index = steps?.IndexOf(input.Strength) ?? -1;
        return index > 0 ? steps[index - 1] : 0;
    }

    internal int LoreTier(DreamInfluence input)
    {
        if (Kind == DreamworkKind.Masterpiece)
            return Math.Max(1, (DreamworkDef.Rules.masterpiecePower - input.Strength + 1) / 2);
        if (!IsStudy)
            return 0;
        var steps = InfluenceDecayDef.ForAspect(input.Affinity)?.tiers;
        return steps == null ? 0 : steps.Count - steps.IndexOf(input.Strength);
    }

    internal TaggedString Check(Campaign campaign, Pawn actor, Thing site, DreamInfluence input,
        IReadOnlyList<Thing> supplies, out List<Thing> reserved)
    {
        reserved = new List<Thing>();
        if (actor is not { Spawned: true, IsColonistPlayerControlled: true, Downed: false, Drafted: false }
            || !campaign.IsMember(actor) || site is not { Spawned: true } || site.Map != actor.Map
            || site.IsForbidden(actor) || site.TryGetComp<AltarComp>() == null)
            return "Cultist.Dreamwork.NeedAltar".Translate();

        PersonalDream dream = campaign.DreamOf(actor);
        int now = Find.TickManager.TicksGame;
        var rules = DreamworkDef.Rules;
        if (UsesCanvas)
        {
            if (Kind == DreamworkKind.Distract && (tokenExpiry <= now || tokenExpiry != campaign.InvestigationDeadline(site.Map)))
                return "Cultist.Dreamwork.NoInquiry".Translate();
            Thing painting = supplies.FirstOrDefault(t => t.def == rules.canvas);
            if (painting == null)
                return "Cultist.Dreamwork.NeedCanvas".Translate(Campaign.RiteRadius);
            reserved.Add(painting);
            return TaggedString.Empty;
        }

        if (Kind is DreamworkKind.PaintFear or DreamworkKind.PaintFascination)
        {
            var risks = Kind == DreamworkKind.PaintFear ? dream?.Fear : dream?.Fascination;
            if (tokenExpiry <= now || risks?.Contains(tokenExpiry) != true)
                return "Cultist.Dreamwork.Faded".Translate();
        }
        else if (input == null || input.Expires <= now || dream?.Influences.Contains(input) != true)
            return "Cultist.Dreamwork.Faded".Translate();

        if (IsStudy)
        {
            var school = rules.School(input.Affinity);
            if (school == null)
                return "Cultist.Dreamwork.Faded".Translate();
            if (Kind == DreamworkKind.Subvert)
            {
                if (input.Affinity == Destination || (Destination != school.subvertTo && Destination != Aspect.Knock))
                    return "Cultist.Dreamwork.Faded".Translate();
            }
            else if (Destination != input.Affinity || NextStrength(input) == 0)
                return "Cultist.Dreamwork.Max".Translate();

            if (Kind == DreamworkKind.Combine)
            {
                if (tokenExpiry <= now || MatchingTwin(dream, input)?.Expires != tokenExpiry)
                    return "Cultist.Dreamwork.NeedTwin".Translate();
            }
            else if (tokenExpiry <= now || !dream.Memory.Contains(tokenExpiry))
                return "Cultist.Dreamwork.NeedMemory".Translate();
        }

        if (FabricCost > 0)
        {
            SkillRecord skill = actor.skills?.GetSkill(SkillDefOf.Artistic);
            if (skill == null || skill.TotallyDisabled)
                return "Cultist.Dreamwork.CannotPaint".Translate();
            if (Kind == DreamworkKind.Masterpiece)
            {
                if (input.Affinity != Destination || rules.School(Destination)?.masterpiece == null)
                    return "Cultist.Dreamwork.Faded".Translate();
                if (campaign.HasPainted(Destination))
                    return "Cultist.Dreamwork.Painted".Translate();
                if (skill.Level < rules.artisticSkill)
                    return "Cultist.Dreamwork.NeedArtist".Translate(rules.artisticSkill);
            }
            int needed = FabricCost;
            foreach (Thing stack in supplies.Where(t => t.def == rules.fabric))
            {
                reserved.Add(stack);
                needed -= stack.stackCount;
                if (needed <= 0)
                    break;
            }
            if (needed > 0)
                return "Cultist.Dreamwork.NeedFabric".Translate(FabricCost, Campaign.RiteRadius);
        }

        int tier = LoreTier(input);
        if (tier > 0)
        {
            Thing lore = supplies.Where(t => t.TryGetComp<RitualMaterial>() is { } mat
                    && mat.Aspect == Destination && mat.LoreTier >= tier)
                .OrderBy(t => t.TryGetComp<RitualMaterial>().LoreTier).FirstOrDefault();
            if (lore == null)
                return "Cultist.Dreamwork.NeedLore".Translate(("Cultist.Aspect." + Destination).Translate(), tier);
            reserved.Add(lore);
        }
        return TaggedString.Empty;
    }

    internal void SpendDreamCards(PersonalDream dream, DreamInfluence input)
    {
        switch (Kind)
        {
            case DreamworkKind.Combine:
                dream.Influences.Remove(MatchingTwin(dream, input));
                break;
            case DreamworkKind.Intensify:
            case DreamworkKind.Subvert:
                dream.Memory.Remove(tokenExpiry);
                break;
            case DreamworkKind.PaintFear:
                dream.Fear.Remove(tokenExpiry);
                break;
            case DreamworkKind.PaintFascination:
                dream.Fascination.Remove(tokenExpiry);
                break;
        }
        if (input != null)
            dream.Influences.Remove(input);
        dream.ClearResolvedCrises();
    }
}

public sealed partial class Campaign
{
    private HashSet<Aspect> paintedMasterpieces = new();
    private Quest galleryQuest;

    internal bool HasPainted(Aspect aspect) => paintedMasterpieces.Contains(aspect);
    internal int MasterpieceCount => paintedMasterpieces.Count;

    private void ExposeDreamArt()
    {
        Scribe_Collections.Look(ref paintedMasterpieces, "paintedMasterpieces", LookMode.Value);
        Scribe_References.Look(ref galleryQuest, "galleryQuest");
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            paintedMasterpieces ??= new HashSet<Aspect>();
    }

    private void RecordPainting(Pawn artist, Aspect aspect, Thing painting)
    {
        if (!paintedMasterpieces.Add(aspect))
            return;
        var rules = DreamworkDef.Rules;
        var missing = rules.schools.Where(s => !paintedMasterpieces.Contains(s.aspect))
            .Select(s => s.masterpiece.LabelCap.ToString()).ToList();
        if (missing.Count != 0)
        {
            var body = "Cultist.Dreamwork.Quest".Translate(MasterpieceCount, rules.schools.Count,
                rules.galleryReward.LabelCap, string.Join("\n", missing));
            if (galleryQuest == null)
                galleryQuest = CreateCampaignQuest("Cultist.Dreamwork.QuestTitle".Translate(), body, 2);
            else if (galleryQuest.State == QuestState.Ongoing)
                galleryQuest.description = body;
            return;
        }

        EndCampaignQuest(ref galleryQuest, QuestEndOutcome.Success);
        Thing gift = ThingMaker.MakeThing(rules.galleryReward);
        if (!GenPlace.TryPlaceThing(gift, painting.Position, painting.Map, ThingPlaceMode.Near))
            DropPodUtility.DropThingsNear(DropCellFinder.TradeDropSpot(artist.Map), artist.Map, new List<Thing> { gift });
        var card = CultistCatalogDef.BySourceId("paintingmastersecrethistories");
        Find.LetterStack.ReceiveLetter("Cultist.Dreamwork.QuestTitle".Translate(),
            card.description + "\n\n" + "Cultist.Dreamwork.Gift".Translate(gift.LabelCap), LetterDefOf.PositiveEvent,
            gift.Spawned ? gift : painting);
    }

    internal Thing ClosestDreamAltar(Pawn pawn) =>
        pawn.Map?.listerThings.ThingsOfDef(ThingDef.Named("Cultist_Altar"))
            .Where(t => !t.IsForbidden(pawn) && pawn.CanReserveAndReach(t, PathEndMode.Touch, Danger.Some))
            .OrderBy(t => t.Position.DistanceToSquared(pawn.Position)).FirstOrDefault();

    internal int DreamworkTicks(int jobId, Pawn actor, Thing site)
    {
        DreamworkDef rules = DreamworkDef.Rules;
        var order = altarRiteOrders.GetValueOrDefault(jobId)?.Dreamwork;
        return order?.Kind switch
        {
            DreamworkKind.Masterpiece => rules.masterpieceTicks,
            DreamworkKind.PaintFear or DreamworkKind.PaintFascination or DreamworkKind.PaintInfluence => rules.canvasTicks,
            _ => CalculateStudyTicks(actor, site, rules.studyTicks)
        };
    }

    internal bool OrderDreamwork(Pawn actor, Thing site, DreamworkOrder work, DreamInfluence input)
    {
        var supplies = NearbyMaterials(actor, site, DreamworkDef.Rules).ToList();
        TaggedString reason = work.Check(this, actor, site, input, supplies, out var reserved);
        if (!reason.NullOrEmpty())
        {
            Messages.Message(reason, actor, MessageTypeDefOf.RejectInput);
            return false;
        }
        return AltarComp.OrderRite(actor, site, AltarAction.Dreamwork, reserved,
            details: new AltarRiteOrder(input) { Dreamwork = work });
    }

    private void FinishDreamwork(Job job, Pawn actor, Thing site, DreamworkOrder work, DreamInfluence input)
    {
        var supplies = job.targetQueueB?.Select(t => t.Thing).Distinct().ToList() ?? new List<Thing>();
        if (work == null || supplies.Any(t => !IsRiteMaterial(actor, site, t)
            || !actor.CanReach(t, PathEndMode.Touch, Danger.Some)))
        {
            Messages.Message("Cultist.Dreamwork.InputsChanged".Translate(), site, MessageTypeDefOf.RejectInput);
            return;
        }
        TaggedString reason = work.Check(this, actor, site, input, supplies, out var reserved);
        if (!reason.NullOrEmpty())
        {
            Messages.Message(reason, actor, MessageTypeDefOf.RejectInput);
            return;
        }

        var rules = DreamworkDef.Rules;
        PersonalDream dream = RegisterDreamer(actor);
        int now = Find.TickManager.TicksGame;
        if (work.UsesCanvas)
        {
            reserved.Single().Destroy();
            if (work.Kind == DreamworkKind.Distract)
                DivertInvestigation(actor);
            else
            {
                dream.Memory.Add(now + GenDate.TicksPerDay);
                Messages.Message("Cultist.Dreamwork.Recalled".Translate(actor.LabelShortCap),
                    actor, MessageTypeDefOf.PositiveEvent);
            }
        }
        else if (work.IsStudy)
        {
            bool subvert = work.Kind == DreamworkKind.Subvert;
            int strength = subvert ? input.Strength : DreamworkOrder.NextStrength(input);
            int expiry = subvert ? input.Expires : now + InfluenceDecayDef.ForAspect(work.Destination).DurationTicks;
            work.SpendDreamCards(dream, input);
            dream.Influences.Add(new DreamInfluence { Affinity = work.Destination, Strength = strength, Expires = expiry });
            actor.skills?.Learn(SkillDefOf.Intellectual, 90f);
            Messages.Message("Cultist.Dreamwork.Studied".Translate(actor.LabelShortCap,
                ("Cultist.Aspect." + work.Destination).Translate(), strength), actor, MessageTypeDefOf.PositiveEvent);
        }
        else
        {
            bool master = work.Kind == DreamworkKind.Masterpiece;
            ThingDef product = master ? rules.School(work.Destination).masterpiece : rules.canvas;
            Thing art = ThingMaker.MakeThing(product);
            if (!GenPlace.TryPlaceThing(art, site.Position, site.Map, ThingPlaceMode.Near))
            {
                art.Destroy();
                Messages.Message("Cultist.Dreamwork.NoRoom".Translate(), site, MessageTypeDefOf.RejectInput);
                return;
            }
            work.SpendDreamCards(dream, input);
            int needed = work.FabricCost;
            foreach (Thing stack in reserved.Where(t => t.def == rules.fabric))
            {
                int take = Math.Min(needed, stack.stackCount);
                stack.SplitOff(take).Destroy();
                needed -= take;
                if (needed == 0)
                    break;
            }
            if (master)
            {
                dream.Comfort.Add(now + GenDate.TicksPerDay);
                RecordPainting(actor, work.Destination, art);
            }
            actor.skills.Learn(SkillDefOf.Artistic, master ? 450f : 150f);
            AddNotoriety(master ? rules.masterpieceNotoriety : rules.canvasNotoriety, site, actor);
            Messages.Message((master ? "Cultist.Dreamwork.Mastered" : "Cultist.Dreamwork.PaintedCanvas")
                .Translate(actor.LabelShortCap, art.LabelCap), art, MessageTypeDefOf.PositiveEvent);
        }
        PlayCultistSound("Cultist_Sfx_CardTransform");
    }
}
