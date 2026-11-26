namespace NPC_Plugin_Chooser_2.BackEnd;

public static class ModlistParser
{
    /// <summary>The enabled mod folder names in modlist.txt lines: those starting with '+'.</summary>
    public static HashSet<string> ParseEnabledModNames(IEnumerable<string> modlistLines)
    {
        var enabledMods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in modlistLines)
        {
            if (line.StartsWith('+'))
            {
                enabledMods.Add(line.Substring(1).Trim());
            }
        }
        return enabledMods;
    }
}
