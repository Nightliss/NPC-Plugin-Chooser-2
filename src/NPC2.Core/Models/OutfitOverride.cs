using System.ComponentModel;

namespace NPC2.Core.Models;

public enum OutfitOverride
{
    [Description("Use the setting from the mod")]
    UseModSetting,

    [Description("Always include the outfit")]
    Yes,

    [Description("Never include the outfit")]
    No
}