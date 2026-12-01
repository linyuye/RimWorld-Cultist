using System.Collections.Generic;
using System.Reflection;
using RimWorld;
using Verse;

namespace Cultist;

public sealed partial class Campaign
{
    // The vanilla save can contain pending removals, and the removal tick does not recheck them.
    private static readonly FieldInfo PendingIdeoRemovals = typeof(IdeoManager)
        .GetField("toRemove", BindingFlags.Instance | BindingFlags.NonPublic);

    private void EnsureChurchFactions()
    {
        if (!ModsConfig.IdeologyActive)
            return;

        foreach (CultPathDef path in DefDatabase<CultPathDef>.AllDefsListForReading)
        {
            if (path.churchFaction != null)
                EnsureFaction(path.churchFaction.defName);
        }

        if (church != null)
            BindChurchToFaction(ActivePath);
    }

    private void BindChurchToFaction(CultPathDef path)
    {
        if (path.churchFaction == null
            || EnsureFaction(path.churchFaction.defName) is not { } faction)
            return;

        faction.ideos ??= new FactionIdeosTracker(faction);
        faction.ideos.SetPrimary(church);

        if (PendingIdeoRemovals?.GetValue(Find.IdeoManager) is List<Ideo> pending)
            pending.Remove(church);
    }
}
