using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace Cultist;

internal sealed class AltarRiteOrder : IExposable
{
    internal Pawn Actor;
    internal Pawn Sacrifice;
    internal bool SacrificeSelected;
    internal SummonSpiritDef Spirit;
    internal CultistRiteDef Rite;
    internal DreamworkOrder Dreamwork;
    internal ThingDef OrderedBook;
    internal int StockExpiry;
    private DreamInfluence influence;

    public AltarRiteOrder() { }

    internal AltarRiteOrder(DreamInfluence influence)
    {
        if (influence != null)
            this.influence = new DreamInfluence
            {
                Affinity = influence.Affinity,
                Strength = influence.Strength,
                Expires = influence.Expires
            };
    }

    internal bool ResolveInfluence(Campaign campaign, out DreamInfluence result)
    {
        result = influence == null ? null : campaign.DreamOf(Dreamwork == null ? campaign.Leader : Actor)?.Influences.FirstOrDefault(candidate =>
            candidate.Affinity == influence.Affinity && candidate.Strength == influence.Strength
            && candidate.Expires == influence.Expires && candidate.Expires > Find.TickManager.TicksGame);
        return influence == null || result != null;
    }

    public void ExposeData()
    {
        Scribe_References.Look(ref Actor, "actor");
        Scribe_References.Look(ref Sacrifice, "sacrifice");
        Scribe_Values.Look(ref SacrificeSelected, "sacrificeSelected");
        Scribe_Defs.Look(ref Spirit, "spirit");
        Scribe_Defs.Look(ref Rite, "rite");
        Scribe_Deep.Look(ref Dreamwork, "dreamwork");
        Scribe_Defs.Look(ref OrderedBook, "orderedBook");
        Scribe_Values.Look(ref StockExpiry, "stockExpiry");
        Scribe_Deep.Look(ref influence, "selectedInfluence");
    }
}

public sealed partial class Campaign
{
    private Dictionary<int, AltarRiteOrder> altarRiteOrders = new();

    private void ExposeAltarRiteOrders()
    {
        Scribe_Collections.Look(ref altarRiteOrders, "altarRiteOrders", LookMode.Value, LookMode.Deep);
        if (Scribe.mode == LoadSaveMode.PostLoadInit)
            altarRiteOrders ??= new Dictionary<int, AltarRiteOrder>();
    }

    internal void TrackAltarRiteOrder(int jobId, Pawn actor, AltarRiteOrder order)
    {
        order.Actor = actor;
        altarRiteOrders.Add(jobId, order);
    }

    internal void DiscardAltarRiteOrder(int jobId) => altarRiteOrders.Remove(jobId);

    private void PruneAltarRiteOrders()
    {
        if (altarRiteOrders.Count == 0)
            return;
        foreach (var entry in altarRiteOrders.ToArray())
        {
            var jobs = entry.Value?.Actor?.jobs;
            if (jobs == null || !jobs.AllJobs().Any(candidate => candidate.loadID == entry.Key))
                DiscardAltarRiteOrder(entry.Key);
        }
    }

    internal void FinishAltarRiteOrder(Job job, Pawn actor, Thing altar, Thing loreBook)
    {
        if (!altarRiteOrders.Remove(job.loadID, out AltarRiteOrder order) || order.Actor != actor)
        {
            Messages.Message("Cultist.RiteInputsChanged".Translate(), altar, MessageTypeDefOf.RejectInput);
            return;
        }
        if (!order.ResolveInfluence(this, out DreamInfluence influence))
        {
            string reason = order.Dreamwork == null ? "Cultist.RiteInputsChanged" : "Cultist.Dreamwork.Faded";
            Messages.Message(reason.Translate(), altar, MessageTypeDefOf.RejectInput);
            return;
        }

        if ((AltarAction)job.count == AltarAction.OrderBook)
        {
            FinishMorlandOrder(actor, altar, order.OrderedBook, order.StockExpiry);
            return;
        }

        if ((AltarAction)job.count == AltarAction.Dreamwork)
        {
            FinishDreamwork(job, actor, altar, order.Dreamwork, influence);
            return;
        }

        if ((AltarAction)job.count == AltarAction.ConsecrateScar)
        {
            TryConsecrateScar(actor, influence, altar);
            return;
        }

        Thing tool = job.targetB.Thing;
        Pawn assistant = job.targetC.Thing as Pawn;
        Pawn sacrifice = order.Sacrifice;
        if (!CanLeadRite(actor) || !IsRiteUnlocked(order.Rite)
            || (job.targetQueueB is { Count: > 0 } && !IsRiteMaterial(actor, altar, loreBook))
            || (job.targetB.IsValid && !IsRiteMaterial(actor, altar, tool))
            || (job.targetC.IsValid && (assistant is not { Spawned: true, Dead: false, Downed: false }
                || assistant.Map != altar.Map || !assistant.IsColonist || !IsMember(assistant)))
            || (order.SacrificeSelected && (sacrifice is not { Spawned: true, Dead: false }
                || sacrifice.Map != altar.Map
                || !(sacrifice.IsPrisonerOfColony || sacrifice.IsSlaveOfColony || sacrifice.IsColonist))))
        {
            Messages.Message("Cultist.RiteInputsChanged".Translate(), altar, MessageTypeDefOf.RejectInput);
            return;
        }

        TrySummonSpiritWithRite(actor, altar, order.Spirit, order.Rite, loreBook, tool, influence, assistant, sacrifice);
    }
}
