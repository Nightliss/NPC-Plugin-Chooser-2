using NPC2.Core.Models;

namespace NPC2.Core.Services.ModIssues;

public static class ModIssueTypeNames
{
    public static string GetDisplayName(ModIssueType type) => type switch
    {
        ModIssueType.MissingFaceGenMesh => "Missing FaceGen mesh",
        ModIssueType.MissingFaceGenTint => "Missing FaceGen tint",
        ModIssueType.DarkFaceMismatch => "Dark-face mismatch",
        ModIssueType.MissingArmaMesh => "Missing mesh",
        ModIssueType.MissingWeightSibling => "Missing weight sibling",
        ModIssueType.MissingAltTexture => "Missing alt texture",
        ModIssueType.MissingNifTexture => "Missing texture",
        ModIssueType.ModNotInstalled => "Mod not installed",
        ModIssueType.MissingHeadPartPlugin => "Missing required mod",
        ModIssueType.OutOfScopeAsset => "Out-of-scope asset",
        _ => type.ToString(),
    };
}
