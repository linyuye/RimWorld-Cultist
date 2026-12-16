using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace Cultist;

public enum AltarAction
{
    Succeed, Promote, Mark, Vigil, Expedition, RelieveMemory, RelieveFear, RelieveComfort, AnswerInquiry, SignWitness,
    CalmWeather, GuardianAvatar, GuardianBlessing, ApostleGreatWork, KnockVictory, ConsecrateScar, Summon,
    Dreamwork = 30, OrderBook
}

public sealed class AltarProperties : CompProperties
{
    public AltarProperties() => compClass = typeof(AltarComp);
}

public sealed class AltarComp : ThingComp
{
    public override IEnumerable<FloatMenuOption> CompFloatMenuOptions(Pawn pawn)
    {
        if (Campaign.Current is not { } campaign || !pawn.IsColonistPlayerControlled
            || !campaign.IsMember(pawn))
            yield break;

        if (campaign.CanSucceed(pawn))
            yield return Option(pawn, AltarAction.Succeed);
        if (campaign.Rank(pawn) < 3)
            yield return Option(pawn, AltarAction.Promote, campaign.PromotionRequirement(pawn));
        yield return new FloatMenuOption("Cultist.Dreamwork.Open".Translate(),
            () => Find.WindowStack.Add(new DreamworkWindow(campaign, pawn, parent)));
        yield return new FloatMenuOption("Cultist.Morland.Open".Translate(),
            () => Find.WindowStack.Add(new MorlandWindow(campaign, pawn, parent)));
        string fascinationHours = campaign.CrisisHoursLeft(pawn, fear: false);
        if (campaign.CanRelieve(pawn, AltarAction.RelieveMemory))
            yield return Option(pawn, AltarAction.RelieveMemory, label: ReliefLabel(AltarAction.RelieveMemory, fascinationHours));
        else if (fascinationHours != null && !campaign.CanRelieve(pawn, AltarAction.RelieveFear))
            yield return Option(pawn, AltarAction.RelieveMemory,
                "Cultist.Dreamwork.NoMemory".Translate(fascinationHours));
        if (campaign.CanRelieve(pawn, AltarAction.RelieveFear))
            yield return Option(pawn, AltarAction.RelieveFear, label: ReliefLabel(AltarAction.RelieveFear, fascinationHours));
        string despairHours = campaign.CrisisHoursLeft(pawn, fear: true);
        if (campaign.CanRelieve(pawn, AltarAction.RelieveComfort))
            yield return Option(pawn, AltarAction.RelieveComfort, label: despairHours == null
                ? default : "Cultist.Altar.RelieveComfortCountdown".Translate(despairHours));
        else if (despairHours != null && campaign.DreamOf(pawn).Comfort.Count == 0)
            yield return Option(pawn, AltarAction.RelieveComfort,
                "Cultist.Altar.DespairMissingComfort".Translate(despairHours));
        if (campaign.CanSignWitness(pawn))
            yield return Option(pawn, AltarAction.SignWitness);
        if (campaign.CanConsecrateScar(pawn))
            yield return new FloatMenuOption("Cultist.Altar.ConsecrateScar".Translate(),
                () => Find.WindowStack.Add(new ScarConsecrationWindow(campaign, pawn, parent)));
        if (campaign.CanCalmThresholdWeather(pawn))
            yield return Option(pawn, AltarAction.CalmWeather);
        if (campaign.CanRefoundSociety)
            yield return new FloatMenuOption("Cultist.Altar.SpawnRefoundJournal".Translate(),
                () => campaign.SpawnRefoundJournal(pawn, parent));
        if (campaign.GuardianNameActive)
        {
            if (campaign.CanInvokeGuardianBoon)
            {
                yield return Option(pawn, AltarAction.GuardianAvatar,
                    label: "Cultist.Altar.GuardianAvatar".Translate(campaign.GuardianNameTitle));
                yield return Option(pawn, AltarAction.GuardianBlessing,
                    label: "Cultist.Altar.GuardianBlessing".Translate(campaign.GuardianNameTitle));
            }
            else
            {
                yield return new FloatMenuOption("Cultist.Altar.GuardianCooldown".Translate(campaign.GuardianBoonDaysLeft), null);
            }
        }
        if (!campaign.CanLeadRite(pawn))
            yield break;
        if (campaign.CurrentApostleStage == ApostleStage.Active && !campaign.ApostleVigilInProgress)
            yield return Option(pawn, AltarAction.ApostleGreatWork, campaign.ApostleGreatWorkRequirement(pawn, parent));
        if (campaign.CanAnswerInquiry(pawn))
            yield return Option(pawn, AltarAction.AnswerInquiry);
        yield return new FloatMenuOption("Cultist.Altar.Summon".Translate(),
            () => Find.WindowStack.Add(new SummonWindow(campaign, pawn, parent)));
        if (campaign.CanOpenBureauCounterOffensive())
            yield return new FloatMenuOption("Cultist.Altar.BureauCounter".Translate(campaign.NextBureauActNumber),
                () => campaign.OpenBureauActDialog(pawn));
        yield return new FloatMenuOption("Cultist.Altar.BountyHub".Translate(),
            () => campaign.OpenBountyAndSupportHub(pawn));
        if (campaign.CanReopenRivalFortress())
            yield return new FloatMenuOption("Cultist.Altar.RivalFortress".Translate(),
                () => campaign.OpenRivalStage4Dialog(pawn.Map));
        if (campaign.ChurchAspect == Aspect.Knock && !campaign.Completed)
            yield return Option(pawn, AltarAction.KnockVictory, campaign.KnockVictoryRequirement());

        if (campaign.Marks is >= 3 and < 5)
            yield return Option(pawn, AltarAction.Expedition, campaign.ExpeditionRequirement(pawn));
        if (campaign.Marks < 6)
            yield return Option(pawn, AltarAction.Mark, campaign.MarkRequirement(pawn));
        else if (!campaign.Completed)
            yield return Option(pawn, AltarAction.Vigil, campaign.VigilRequirement(parent));
    }

    private static TaggedString ReliefLabel(AltarAction action, string hours) => hours == null
        ? default : "Cultist.Dreamwork.Countdown".Translate(("Cultist.Altar." + action).Translate(), hours);

    private FloatMenuOption Option(Pawn pawn, AltarAction action, TaggedString why = default, TaggedString label = default)
    {
        Campaign campaign = Campaign.Current;
        TaggedString title = label.NullOrEmpty() ? ("Cultist.Altar." + action).Translate() : label;
        if (!why.NullOrEmpty())
            return new FloatMenuOption(title + ": " + why, null);
        if (!pawn.CanReserveAndReach(parent, PathEndMode.Touch, Danger.Some))
            return new FloatMenuOption("Cultist.Unreachable".Translate(title), null);
        int count = campaign.LoreCost(action, pawn);
        Thing[] books = count == 0 ? System.Array.Empty<Thing>() : Campaign.NearbyMaterials(pawn, parent)
            .Where(item => item.TryGetComp<RitualMaterial>().LoreTier > 0)
            .OrderBy(item => item.TryGetComp<CultistBookComp>() is { HasBeenRead: false })
            .ThenBy(item => item.TryGetComp<RitualMaterial>().LoreTier)
            .ThenBy(item => item.Position.DistanceToSquared(parent.Position)).ToArray();
        if (books.Length < count)
            return new FloatMenuOption(title + ": " + "Cultist.NeedRiteBooks".Translate(count, Campaign.RiteRadius), null);
        if (action == AltarAction.Vigil)
            return new FloatMenuOption(title, () => ChooseVigilInputs(pawn, books));
        var inputs = books.Take(count).ToList();
        var unread = inputs.Where(book => book.TryGetComp<CultistBookComp>() is { HasBeenRead: false }).ToList();
        return new FloatMenuOption(title, () =>
        {
            void Submit() => OrderRite(pawn, parent, action, inputs);
            if (unread.Count == 0)
                Submit();
            else
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                    "Cultist.Book.ConfirmConsume".Translate(string.Join(", ", unread.Select(book => book.LabelCap))), Submit));
        });
    }

    private void ChooseVigilInputs(Pawn pawn, IEnumerable<Thing> books)
    {
        Find.WindowStack.Add(new FloatMenu(books.Select(book => new FloatMenuOption(
            "Cultist.ChooseRiteBook".Translate(book.LabelCap, book.TryGetComp<RitualMaterial>().LoreTier * 2),
            () => ChooseVigilTool(pawn, book))).ToList()));
    }

    private void ChooseVigilTool(Pawn pawn, Thing book)
    {
        Campaign campaign = Campaign.Current;
        int threshold = campaign?.VigilThreshold ?? 8;
        var tools = Campaign.NearbyMaterials(pawn, parent)
            .Where(item => campaign != null && campaign.CanPairVigilMaterials(book, item))
            .Select(tool => new FloatMenuOption(
                "Cultist.ChooseRiteTool".Translate(tool.LabelCap, tool.TryGetComp<RitualMaterial>().ToolLight),
                () => ChooseVigilAssistant(pawn, book, tool))).ToList();
        if (tools.Count == 0)
            Messages.Message("Cultist.NeedRiteTool".Translate(Campaign.RiteRadius, threshold, campaign.ChurchAspectLabel),
                parent, MessageTypeDefOf.RejectInput);
        else
            Find.WindowStack.Add(new FloatMenu(tools));
    }

    private void ChooseVigilAssistant(Pawn pawn, Thing book, Thing tool)
    {
        Campaign campaign = Campaign.Current;
        var helpers = parent.Map.mapPawns.FreeColonistsSpawned
            .Where(other => campaign.IsVigilAssistant(pawn, parent, other, near: true))
            .Select(helper => new FloatMenuOption("Cultist.ChooseRiteAssistant".Translate(helper.LabelShortCap),
                () => OrderRite(pawn, parent, AltarAction.Vigil, new[] { book }, tool, helper))).ToList();
        if (helpers.Count == 0)
            Messages.Message("Cultist.NeedRiteAssistant".Translate(Campaign.RiteRadius), parent, MessageTypeDefOf.RejectInput);
        else
            Find.WindowStack.Add(new FloatMenu(helpers));
    }

    internal static bool OrderRite(Pawn pawn, Thing altar, AltarAction action, IEnumerable<Thing> books = null,
        Thing tool = null, Pawn helper = null, AltarRiteOrder details = null)
    {
        if (Campaign.Current is not { } campaign || !pawn.IsColonistPlayerControlled
            || pawn.Drafted || pawn.Downed || altar is not { Spawned: true }
            || pawn.Map != altar.Map || !pawn.CanReserveAndReach(altar, PathEndMode.Touch, Danger.Some))
        {
            Messages.Message("Cultist.Unreachable".Translate(altar?.LabelCap ?? TaggedString.Empty),
                MessageTypeDefOf.RejectInput);
            return false;
        }
        Job job = JobMaker.MakeJob(CultistDefs.Cultist_AltarRite, altar);
        job.count = (int)action;
        job.targetQueueB = books?.Select(book => new LocalTargetInfo(book)).ToList();
        if (tool != null)
            job.targetB = tool;
        if (helper != null)
            job.targetC = helper;
        int jobId = job.loadID;
        if (details != null)
            campaign.TrackAltarRiteOrder(jobId, pawn, details);
        if (pawn.jobs.TryTakeOrderedJob(job, JobTag.Misc))
            return true;
        if (details != null)
            campaign.DiscardAltarRiteOrder(jobId);
        return false;
    }

    public override string CompInspectStringExtra()
    {
        if (Campaign.Current is not { } campaign || campaign.Stage < CampaignStage.Dreaming)
            return null;
        var summary = "Cultist.AltarSummary".Translate(campaign.Marks, campaign.LearnedLoreTier,
            campaign.Influence, campaign.Fascination, campaign.Fear, campaign.Memory, campaign.Comfort, campaign.ChurchAspectLabel);
        string hq = Campaign.HqSummary(parent);
        string timing = campaign.DreamTiming();
        string investigation = campaign.InvestigationStatus(parent.Map);
        string combined = summary + "\n" + hq;
        if (!string.IsNullOrEmpty(investigation))
            combined += "\n" + investigation;
        return string.IsNullOrEmpty(timing) ? combined : combined + "\n" + timing;
    }
}

public sealed class AltarRiteJob : JobDriver
{
    private IReadOnlyList<Thing> Books => job.targetQueueB?.Select(target => target.Thing).ToArray()
        ?? System.Array.Empty<Thing>();

    public override bool TryMakePreToilReservations(bool errorOnFailed)
    {
        if (!pawn.Reserve(job.targetA, job, errorOnFailed: errorOnFailed))
            return false;
        foreach (Thing book in Books)
        {
            if (book == null || !pawn.Reserve(book, job, errorOnFailed: errorOnFailed))
                return false;
        }
        return !job.targetB.IsValid || pawn.Reserve(job.targetB, job, errorOnFailed: errorOnFailed);
    }

    protected override IEnumerable<Toil> MakeNewToils()
    {
        this.FailOnDespawnedOrNull(TargetIndex.A);
        this.FailOn(() => pawn.Drafted || pawn.Downed || job.targetA.Thing.IsForbidden(pawn)
            || Campaign.Current?.IsMember(pawn) != true);
        yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch);
        int riteTicks = Campaign.EvaluateHqTraits(job.targetA.Thing).HasFlag(HqTrait.Sanctuary) ? 210 : 300;
        if ((AltarAction)job.count == AltarAction.Dreamwork)
            riteTicks = Campaign.Current.DreamworkTicks(job.loadID, pawn, job.targetA.Thing);
        yield return Toils_General.Wait(riteTicks).WithProgressBarToilDelay(TargetIndex.A)
            .FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch);
        yield return Toils_General.Do(() =>
        {
            if (Campaign.Current is not { } campaign)
                return;
            Thing site = job.targetA.Thing;
            IReadOnlyList<Thing> books = Books;
            AltarAction action = (AltarAction)job.count;
            if (!Campaign.HasRiteLore(pawn, site, books, campaign.LoreCost(action, pawn)))
            {
                Messages.Message("Cultist.RiteInputsChanged".Translate(), site, MessageTypeDefOf.RejectInput);
                return;
            }

            switch (action)
            {
                case AltarAction.Succeed: campaign.Succeed(pawn); break;
                case AltarAction.Promote: campaign.Promote(pawn, books, site); break;
                case AltarAction.Mark: campaign.RecordMark(pawn, books, site); break;
                case AltarAction.Expedition: campaign.OpenExpedition(pawn); break;
                case AltarAction.AnswerInquiry: campaign.AnswerInquiry(pawn, site, books); break;
                case AltarAction.SignWitness: campaign.SignWitness(pawn); break;
                case AltarAction.RelieveMemory:
                case AltarAction.RelieveFear:
                case AltarAction.RelieveComfort: campaign.Relieve(pawn, (AltarAction)job.count); break;
                case AltarAction.Vigil: campaign.BeginVigil(pawn, site, books[0], job.targetB.Thing, job.targetC.Thing as Pawn); break;
                case AltarAction.CalmWeather: campaign.CalmThresholdWeather(pawn, site); break;
                case AltarAction.GuardianAvatar: campaign.InvokeGuardianNameAvatar(pawn, site); break;
                case AltarAction.GuardianBlessing: campaign.InvokeGuardianNameBlessing(pawn, site); break;
                case AltarAction.ApostleGreatWork: campaign.BeginApostleGreatWork(pawn, site); break;
                case AltarAction.KnockVictory:
                    if (campaign.CanLeadRite(pawn))
                        campaign.TriggerKnockSevenScarsVictory(pawn, site);
                    break;
                case AltarAction.ConsecrateScar:
                case AltarAction.Summon:
                case AltarAction.Dreamwork:
                case AltarAction.OrderBook:
                    campaign.FinishAltarRiteOrder(job, pawn, site, books.FirstOrDefault());
                    break;
            }
        });
    }
}
