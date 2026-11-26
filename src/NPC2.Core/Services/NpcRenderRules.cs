using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Skyrim;
using NPC2.Core.Models;

namespace NPC2.Core.Services;

public static class NpcRenderRules
{
    private static readonly IReadOnlySet<string> Empty =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private static readonly FormKey ActorTypeGhostKeyword =
        Mutagen.Bethesda.FormKeys.SkyrimSE.Skyrim.Keyword.ActorTypeGhost.FormKey;

    public static bool HasGhostKeyword(INpcGetter npc)
        => npc.Keywords?.Any(k => k.FormKey.Equals(ActorTypeGhostKeyword)) == true;

    /// <summary>
    /// The FaceGen shape names antler Remove hides, resolved through a caller-supplied head-part resolver.
    /// Shared by the mugshot renderer and the outfit identity stamp so both agree on what is hidden.
    /// </summary>
    public static IReadOnlySet<string> CollectAntlerHiddenShapeNames(
        INpcGetter npcGetter, ModSetting? modSetting, Settings settings,
        Func<IFormLinkGetter<IHeadPartGetter>, IHeadPartGetter?> resolveHeadPart)
    {
        if (modSetting == null)
        {
            return Empty;
        }

        if (settings.GetEffectiveRenderAntlerMode(modSetting) != AntlerHandlingMode.Remove)
        {
            return Empty;
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (IFormLinkGetter<IHeadPartGetter> hpLink in npcGetter.HeadParts)
        {
            if (hpLink == null || hpLink.IsNull)
            {
                continue;
            }

            IHeadPartGetter? hpRec = resolveHeadPart(hpLink);
            if (hpRec == null)
            {
                continue;
            }

            // Mirror WigForwarder.CollectAntlerHeadPartRemoval: the whole head part is
            // an antler (keyword-detected OR its own EditorID designated = "remove the
            // whole head part") → hide its own shape AND every ExtraPart shape; else
            // hide only the individually-designated ExtraPart shapes.
            bool groupAuto = modSetting.DetectedAntlerHeadParts.Contains(hpLink.FormKey);
            bool mainRemoved = groupAuto ||
                settings.IsManualAntlerHeadPart(hpRec.EditorID, modSetting.DisplayName, npcGetter.FormKey);

            if (mainRemoved && !string.IsNullOrEmpty(hpRec.EditorID))
            {
                names.Add(hpRec.EditorID);
            }

            if (hpRec.ExtraParts != null)
            {
                foreach (IFormLinkGetter<IHeadPartGetter> extraLink in hpRec.ExtraParts)
                {
                    if (extraLink == null || extraLink.IsNull)
                    {
                        continue;
                    }

                    IHeadPartGetter? extraRec = resolveHeadPart(extraLink);
                    if (string.IsNullOrEmpty(extraRec?.EditorID))
                    {
                        continue;
                    }

                    if (mainRemoved ||
                        settings.IsManualAntlerHeadPart(extraRec.EditorID, modSetting.DisplayName, npcGetter.FormKey))
                    {
                        names.Add(extraRec.EditorID);
                    }
                }
            }
        }
        return names;
    }

    public static HashSet<ModKey> SelectEnabledLoadOrderPluginsToIndex(
        IEnumerable<(ModKey Key, bool Enabled)>? loadOrder,
        IEnumerable<ModKey>? baseGamePlugins,
        IEnumerable<ModKey>? creationClubPlugins)
    {
        var keys = new HashSet<ModKey>();
        if (loadOrder == null)
        {
            return keys;
        }

        foreach ((ModKey key, bool enabled) in loadOrder)
        {
            if (enabled)
            {
                keys.Add(key);
            }
        }

        if (baseGamePlugins != null)
        {
            keys.ExceptWith(baseGamePlugins);
        }

        if (creationClubPlugins != null)
        {
            keys.ExceptWith(creationClubPlugins);
        }

        keys.Remove(ModKey.Null);
        return keys;
    }
}
