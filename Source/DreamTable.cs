using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace Cultist;

public enum DreamReward
{
    // Keep the original rewards readable in existing saves.
    Lore, Light, Fascination, Memory, IntenseLight, BrilliantLight, Fear, Comfort,
    Whisper, TornPage, Rumor, Appetite, Vitality, HiddenAccount, FineCrack, Shiver,
    FrozenAir, Restless, DoorSliver, LostHistory, Insight, MarginalNotes, SealOfFavor,
    Pulse, BrokenThreshold, ShakingHeat, Anger, Hunger, BitterCold, ForbiddenEpic,
    ScholarsNotes, Famine, Drumming, Furnace, Ambiguity, RedResidue, WrongDoor,
    HeartRoar, InterpreterNotes, RedBody, Nectar, WanderingMap, FlawlessIce, FierceEdge
}

public sealed class MansusPoolDef : Def
{
    public int gate;
    public int region;
    public int loreTier = 1;
    public Vector2 mapCoords;
    public float mapDiameter = 108f;
    public List<DreamReward> rewards = new();
    public DreamReward? uniqueOnceReward;
}

public sealed class DreamCardMapping
{
    public DreamReward reward;
    public DreamReward effect;
    public Aspect aspect;
    public int strength;
}

internal static class DreamTable
{
    internal const int GateCount = 5;
    internal const int RegionCount = 3;

    internal static MansusPoolDef PoolDef(int gate, int region) =>
        DefDatabase<MansusPoolDef>.AllDefsListForReading
            .FirstOrDefault(def => def.gate == gate && def.region == region);

    internal static List<DreamReward> Candidates(int gate, int region, bool includeUnique)
    {
        MansusPoolDef def = PoolDef(gate, region);
        var list = new List<DreamReward>();
        if (def != null)
        {
            if (def.rewards != null)
                list.AddRange(def.rewards);
            if (includeUnique && def.uniqueOnceReward is { } unique)
                list.Add(unique);
        }
        if (list.Count == 0)
            list.Add(DreamReward.Rumor);
        return list;
    }

    internal static int LoreTierFor(int gate, int region) =>
        PoolDef(gate, region)?.loreTier ?? (gate >= 4 ? 3 : gate >= 2 ? 2 : 1);

    private static DreamCardMapping Result(DreamReward reward) =>
        DreamworkDef.Rules.rewards.Find(entry => entry.reward == reward);

    internal static (Aspect Affinity, int Strength)? Influence(DreamReward reward) =>
        Result(reward) is { strength: > 0 } result ? (result.aspect, result.strength) : null;

    internal static DreamReward Effect(DreamReward reward) =>
        Result(reward) is { strength: 0 } result ? result.effect : reward;

    internal static CultistCatalogDef InfluenceCard(Aspect aspect, int strength)
    {
        string suffix = strength switch { 2 => "", 6 => "c", 10 => "e", 15 => "g", _ => null };
        if (suffix == null)
            return null;
        return CultistCatalogDef.BySourceId("influence" + aspect.ToString().ToLowerInvariant() + suffix);
    }

    internal static CultistCatalogDef RewardCard(DreamReward reward)
    {
        if (Influence(reward) is { } influence)
            return InfluenceCard(influence.Affinity, influence.Strength);
        return CultistCatalogDef.BySourceId(Effect(reward) switch
        {
            DreamReward.Memory => "fleeting",
            DreamReward.Comfort => "contentment",
            DreamReward.Fear => "dread",
            DreamReward.Fascination => "fascination",
            _ => null
        });
    }

    internal static string Flavour(CultistCatalogDef card)
    {
        string text = card?.description;
        if (string.IsNullOrEmpty(text))
            return "";
        int rules = text.IndexOfAny(new[] { '[', '【' });
        return (rules < 0 ? text : text[..rules]).Trim();
    }

    internal static TaggedString RewardLabel(DreamReward reward, ThingDef lore)
    {
        TaggedString name = ("Cultist.Reward." + reward).Translate();
        if (Influence(reward) is { } influence)
            return "Cultist.DreamInfluenceReward".Translate(name,
                ("Cultist.Aspect." + influence.Affinity).Translate(), influence.Strength);
        DreamReward effect = Effect(reward);
        string effectKey = "Cultist.DreamEffect." + effect;
        TaggedString description = effect is DreamReward.Lore or DreamReward.InterpreterNotes
            ? effectKey.Translate(lore.LabelCap)
            : effectKey.Translate();
        return "Cultist.DreamMappedReward".Translate(name, description);
    }
}
