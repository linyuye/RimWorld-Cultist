using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace Cultist;

public sealed class CultistBookProperties : CompProperties
{
    public AncientLanguageDef requiredLanguage;
    public AncientLanguageDef teachesLanguage;
    public Aspect grantsAspect = Aspect.Lantern;
    public List<Aspect> alternateAspects = new();
    public SkillDef studySkill;
    public int studyExperience;
    public string readingKey;
    public int grantsLoreTier;
    public ThingDef grantsLoreDef;
    public int grantsInfluenceStrength;
    public int siteTier; // 0 = none, 1..4 = tiered world exploration site
    public int readWorkTicks = 600;
    public bool consumeOnRead;

    public CultistBookProperties() => compClass = typeof(CultistBookComp);

    public int VaultTier => grantsLoreDef?.GetCompProperties<RitualMaterialProperties>()?.loreTier ?? siteTier;
    public IEnumerable<Aspect> Readings => alternateAspects.Prepend(grantsAspect);

    internal string StudySummary(Aspect? choice = null)
    {
        var parts = new List<string>();
        if (requiredLanguage != null)
            parts.Add("Cultist.Book.Requires".Translate(requiredLanguage.LabelCap));
        if (teachesLanguage != null)
            parts.Add("Cultist.Book.TeachesLang".Translate(teachesLanguage.LabelCap));
        if (studySkill != null)
            parts.Add("Cultist.Book.Skill".Translate(studySkill.LabelCap, studyExperience));
        if (grantsLoreTier > 0)
        {
            string names = choice.HasValue ? ("Cultist.Aspect." + choice.Value).Translate().ToString()
                : string.Join(" / ", Readings.Select(a => ("Cultist.Aspect." + a).Translate().ToString()));
            parts.Add("Cultist.Book.Lore".Translate(names, grantsLoreTier));
        }
        if (VaultTier > 0)
            parts.Add("Cultist.Book.RevealsSite".Translate(VaultTier));
        return string.Join(" · ", parts);
    }

    internal string ReadingTip(Aspect aspect)
    {
        string tip = StudySummary(aspect);
        if (grantsLoreTier <= 0)
            return tip;
        if (aspect == Aspect.SecretHistories)
        {
            tip += "\n\n" + "Cultist.Book.Memory".Translate();
        }
        else if (grantsInfluenceStrength > 0)
        {
            var card = DreamTable.InfluenceCard(aspect, grantsInfluenceStrength);
            if (card != null)
                tip += "\n\n" + "Cultist.DreamInfluenceReward".Translate(card.LabelCap,
                    ("Cultist.Aspect." + aspect).Translate(), grantsInfluenceStrength);
            tip += "\n" + DreamworkWindow.DecaySummary(aspect, grantsInfluenceStrength);
        }
        if (alternateAspects.Count > 0)
            tip += "\n\n" + "Cultist.Book.OneReading".Translate();
        return tip;
    }
}

public sealed class CultistBookComp : ThingComp
{
    private bool hasBeenRead;
    private int chosenAspect = -1;

    public CultistBookProperties BookProps => (CultistBookProperties)props;
    public bool HasBeenRead => hasBeenRead;
    internal Aspect ReadingAspect => chosenAspect >= 0 ? (Aspect)chosenAspect : BookProps.grantsAspect;

    public override void PostExposeData()
    {
        base.PostExposeData();
        Scribe_Values.Look(ref hasBeenRead, "cultistBookRead");
        Scribe_Values.Look(ref chosenAspect, "cultistReadingAspect", -1);
    }

    public override string CompInspectStringExtra()
    {
        if (hasBeenRead && BookProps.teachesLanguage == null)
            return "Cultist.Book.AlreadyRead".Translate();
        return BookProps.StudySummary();
    }

    public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn pawn)
    {
        if (Campaign.Current is not { } campaign || !pawn.IsColonistPlayerControlled)
            yield break;
        if (hasBeenRead && BookProps.teachesLanguage == null)
            yield break;

        if (BookProps.teachesLanguage is { } taught && campaign.KnowsLanguage(pawn, taught))
        {
            yield return new FloatMenuOption("Cultist.AlreadyKnowsLanguage".Translate(pawn.LabelShortCap, taught.LabelCap), null);
            yield break;
        }
        if (BookProps.studySkill is { } skill && pawn.skills?.GetSkill(skill)?.TotallyDisabled != false)
        {
            yield return new FloatMenuOption("Cultist.Book.CannotPractise".Translate(skill.LabelCap), null);
            yield break;
        }

        if (BookProps.requiredLanguage != null && !campaign.KnowsLanguage(pawn, BookProps.requiredLanguage))
        {
            yield return new FloatMenuOption(
                "Cultist.Book.NeedLangOption".Translate(parent.LabelShortCap, BookProps.requiredLanguage.LabelCap),
                null);
            yield break;
        }

        if (!pawn.CanReserveAndReach(parent, PathEndMode.Touch, Danger.Some))
        {
            yield return new FloatMenuOption(
                "Cultist.Unreachable".Translate("Cultist.Book.ReadOption".Translate(parent.LabelShortCap)),
                null);
            yield break;
        }

        foreach (Aspect aspect in BookProps.Readings)
        {
            string label = "Cultist.Book.ReadOption".Translate(parent.LabelShortCap);
            if (BookProps.alternateAspects.Count > 0)
                label += " · " + ("Cultist.Aspect." + aspect).Translate();
            if (BookProps.grantsLoreTier > 0 && !campaign.IsMember(pawn))
                label += " " + "Cultist.Book.OutsideSociety".Translate();
            var option = new FloatMenuOption(label, () =>
            {
                Job job = JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("Cultist_ReadOccultBook"), parent);
                // A legacy reading job has no choice and uses the book's default route.
                job.count = (int)aspect + 1;
                pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc);
            });
            option.tooltip = new TipSignal(BookProps.grantsLoreTier > 0 && !campaign.IsMember(pawn)
                ? "Cultist.Book.OutsideSociety".Translate().ToString() : BookProps.ReadingTip(aspect));
            yield return option;
        }
    }

    internal void FinishReading(Pawn pawn, int reading)
    {
        if ((hasBeenRead && BookProps.teachesLanguage == null) || !parent.Spawned || pawn.Map != parent.Map
            || !pawn.IsColonistPlayerControlled || pawn.Drafted || pawn.Downed || Campaign.Current is not { } campaign)
            return;
        if (BookProps.requiredLanguage != null && !campaign.KnowsLanguage(pawn, BookProps.requiredLanguage))
            return;

        if (BookProps.teachesLanguage != null)
        {
            if (campaign.KnowsLanguage(pawn, BookProps.teachesLanguage))
                return;
            campaign.GrantLanguage(pawn, BookProps.teachesLanguage);
        }
        if (BookProps.studySkill is { } skill)
        {
            if (pawn.skills?.GetSkill(skill)?.TotallyDisabled != false)
                return;
            pawn.skills.Learn(skill, BookProps.studyExperience, direct: true);
        }
        Aspect aspect = BookProps.alternateAspects.Contains((Aspect)(reading - 1))
            ? (Aspect)(reading - 1) : BookProps.grantsAspect;
        hasBeenRead = true;
        chosenAspect = (int)aspect;
        campaign.ArchiveReading(parent.def);
        if (BookProps.grantsLoreTier > 0 && campaign.IsMember(pawn))
        {
            campaign.LearnLore(pawn, BookProps.grantsLoreTier);
            if (aspect == Aspect.SecretHistories)
                campaign.RecallHistory(pawn);
            else if (BookProps.grantsInfluenceStrength > 0)
                campaign.GrantBookInfluence(pawn, aspect, BookProps.grantsInfluenceStrength);
        }

        if (BookProps.VaultTier > 0)
        {
            int rewardTier = System.Math.Clamp(BookProps.VaultTier, 1, 4);
            if (campaign.SpawnVaultComplexSite(pawn, parent.LabelCap, aspect, rewardTier))
            {
                Campaign.PlayCultistSound("Cultist_Sfx_SiteRevealed");
            }
            else
            {
                campaign.GrantLore(pawn, 1, rewardTier, aspect);
                Campaign.PlayCultistSound("Cultist_Sfx_BookRead");
            }
        }
        else
        {
            Campaign.PlayCultistSound("Cultist_Sfx_BookRead");
        }

        Messages.Message("Cultist.Book.FinishedReading".Translate(pawn.LabelShortCap, parent.LabelShortCap),
            pawn, MessageTypeDefOf.PositiveEvent);
        Campaign.ApplyLibraryStudyBonus(pawn, parent);

        if (BookProps.consumeOnRead && !parent.Destroyed)
            parent.Destroy();
    }
}

public sealed class CultistBookJobDriver : JobDriver
{
    public override bool TryMakePreToilReservations(bool errorOnFailed) =>
        pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed);

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedOrNull(TargetIndex.A);
        this.FailOn(() => pawn.Drafted || pawn.Downed || job.targetA.Thing.IsForbidden(pawn));
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);

        CultistBookComp comp = job.targetA.Thing.TryGetComp<CultistBookComp>();
        int baseTicks = comp?.BookProps.readWorkTicks ?? 600;
        bool isAncient = comp?.BookProps.requiredLanguage != null;
        int ticks = Campaign.CalculateStudyTicks(pawn, job.targetA.Thing, baseTicks, isAncient);
        yield return Toils_General.Wait(ticks).WithProgressBarToilDelay(TargetIndex.A)
            .FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() =>
        {
            job.targetA.Thing?.TryGetComp<CultistBookComp>()?.FinishReading(pawn, job.count);
        });
    }
}

public sealed partial class Campaign
{
    internal void RecallHistory(Pawn pawn) =>
        RegisterDreamer(pawn).Memory.Add(Find.TickManager.TicksGame + GenDate.TicksPerDay);

    internal void GrantBookInfluence(Pawn pawn, Aspect aspect, int strength)
    {
        PersonalDream dream = DreamOf(pawn) ?? (IsMember(pawn) ? RegisterDreamer(pawn) : null);
        if (dream == null)
            return;
        InfluenceDecayDef decay = InfluenceDecayDef.ForAspect(aspect);
        int duration = decay?.DurationTicks ?? PersonalDream.InfluenceDuration;
        dream.Influences.Add(new DreamInfluence
        {
            Affinity = aspect,
            Strength = strength,
            Expires = Find.TickManager.TicksGame + duration
        });
    }

    /// <summary>
    /// Spawns a tiered RimWorld exploration site using native SiteMaker & vanilla/mod SitePartDef templates.
    /// </summary>
    internal bool SpawnBookExplorationSite(Pawn reader, string bookLabel, int tier)
    {
        if (reader?.Map == null)
            return false;

        int clampedTier = System.Math.Clamp(tier, 1, 4);
        int minDist = 3 + clampedTier * 2;
        int maxDist = 8 + clampedTier * 4;
        if (!TileFinder.TryFindNewSiteTile(out PlanetTile tile, reader.Map.Tile, minDist, maxDist,
                tileFinderMode: TileFinderMode.Near))
        {
            Messages.Message("Cultist.ExpeditionUnavailable".Translate(), MessageTypeDefOf.RejectInput);
            return false;
        }

        // Choose native RimWorld site templates (randomized between ItemStash / Outpost / custom shelter)
        var partDefs = new List<SitePartDef>();
        SitePartDef stashDef = DefDatabase<SitePartDef>.GetNamedSilentFail("ItemStash");
        SitePartDef outpostDef = DefDatabase<SitePartDef>.GetNamedSilentFail("Outpost");
        SitePartDef shelterDef = DefDatabase<SitePartDef>.GetNamedSilentFail("Cultist_ScholarShelter");

        if (clampedTier == 1)
        {
            SitePartDef picked = (Rand.Bool && shelterDef != null) ? shelterDef : (stashDef ?? shelterDef);
            if (picked != null) partDefs.Add(picked);
        }
        else
        {
            if (stashDef != null) partDefs.Add(stashDef);
            else if (shelterDef != null) partDefs.Add(shelterDef);

            if (outpostDef != null && (clampedTier >= 3 || Rand.Chance(0.65f)))
                partDefs.Add(outpostDef);
        }

        if (partDefs.Count == 0)
            return false;

        // Select hostile faction for guarded Tier 2+ sites (Suppression Bureau or Rival Long)
        Faction siteFaction = null;
        if (clampedTier >= 2)
        {
            string factionDefName = clampedTier >= 3 && Rand.Bool
                ? "Cultist_RivalLongFaction"
                : "Cultist_SuppressionBureau";
            siteFaction = EnsureFaction(factionDefName) ?? Find.FactionManager.RandomEnemyFaction(allowNonHumanlike: false);
        }

        float threatPoints = System.Math.Max(80f, StorytellerUtility.DefaultThreatPointsNow(reader.Map) * (0.45f + clampedTier * 0.22f));
        Site site = SiteMaker.MakeSite(partDefs, tile, siteFaction, ifHostileThenMustRemainHostile: true, threatPoints: threatPoints);
        if (site == null)
            return false;

        // Populate tiered occult loot into the stash/shelter SitePart
        SitePart lootPart = site.parts.FirstOrDefault(p => p.def == stashDef || p.def == shelterDef) ?? site.parts[0];
        lootPart.things ??= new ThingOwner<Thing>(lootPart);
        PopulateVaultLoot(lootPart.things, clampedTier);

        site.GetComponent<TimeoutComp>()?.StartTimeout((12 + clampedTier * 4) * GenDate.TicksPerDay);
        Find.WorldObjects.Add(site);

        Quest quest = CreateCampaignQuest(
            "Cultist.BookSiteTitle".Translate(clampedTier, bookLabel),
            "Cultist.BookSiteDesc".Translate(bookLabel, clampedTier),
            clampedTier,
            offered: false);
        if (quest != null)
            QuestUtility.SendLetterQuestAvailable(quest);

        Find.LetterStack.ReceiveLetter(
            "Cultist.BookSiteTitle".Translate(clampedTier, bookLabel),
            "Cultist.BookSiteDesc".Translate(bookLabel, clampedTier),
            LetterDefOf.PositiveEvent,
            new LookTargets(site));
        return true;
    }

    private void PopulateVaultLoot(ThingOwner container, int tier)
    {
        // 1. Lore book matching active society aspect & tier
        if (GetLoreDef(System.Math.Clamp(tier, 1, 7)) is { } loreDef)
            container.TryAdd(ThingMaker.MakeThing(loreDef));

        // 2. Society-matched ritual tool scaled by tier
        ThingDef toolDef = CultPathDef.ToolDefFor(ChurchAspect, System.Math.Clamp(tier, 1, 3), crackedIfLantern: tier < 4);
        if (toolDef != null)
            container.TryAdd(ThingMaker.MakeThing(toolDef));

        // 3. Spintriae & optional untranslated codex for Tier 2+
        if (DefDatabase<ThingDef>.GetNamedSilentFail("Cultist_Spintria") is { } spintriaDef)
        {
            Thing coins = ThingMaker.MakeThing(spintriaDef);
            coins.stackCount = tier * 2;
            container.TryAdd(coins);
        }
        if (tier >= 2 && DefDatabase<ThingDef>.GetNamedSilentFail("Cultist_AncientCodex") is { } codexDef)
            container.TryAdd(ThingMaker.MakeThing(codexDef));
    }
}
