namespace NPC2.Core.Services;
/// <summary>
/// A container for the results of the asynchronous FaceGen scan.
/// </summary>
public class FaceGenScanResult
{
    /// <summary>
    /// Dictionary where keys are plugin names (e.g., "Skyrim.esm") and values are the set of facegen file names.
    /// </summary>
    public Dictionary<string, HashSet<string>> FaceGenFiles { get; }

    /// <summary>
    /// True if at least one mesh file (*.nif) was found.
    /// </summary>
    public bool MeshesExist { get; }

    /// <summary>
    /// True if at least one texture file (*.dds) was found.
    /// </summary>
    public bool TexturesExist { get; }

    /// <summary>
    /// True if either meshes or textures were found.
    /// </summary>
    public bool AnyFilesFound => MeshesExist || TexturesExist;

    public FaceGenScanResult(Dictionary<string, HashSet<string>> faceGenFiles, bool meshesExist, bool texturesExist)
    {
        FaceGenFiles = faceGenFiles;
        MeshesExist = meshesExist;
        TexturesExist = texturesExist;
    }
}

public static class FaceGenScanner
{
    private const string FaceGeom = "facegeom";
    private const string FaceTint = "facetint";

    public static FaceGenScanResult CreateFaceGenScanResultFromCache(
        IEnumerable<string> folderPaths,
        string displayName,
        Dictionary<string, HashSet<string>> allFaceGenLooseFiles,
        Dictionary<string, HashSet<string>> allFaceGenBsaFiles)
    {
        var filesDict = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        bool meshesExist = false;
        bool texturesExist = false;

        // 1. Process loose files from the cache
        foreach (string modPath in folderPaths)
        {
            if (allFaceGenLooseFiles.TryGetValue(modPath, out HashSet<string>? looseFiles))
            {
                foreach (string filePath in looseFiles)
                {
                    ProcessFilePath(filePath, ref meshesExist, ref texturesExist, filesDict);
                }
            }
        }

        // 2. Process BSA files from the cache
        if (allFaceGenBsaFiles.TryGetValue(displayName, out HashSet<string>? bsaFiles))
        {
            foreach (string filePath in bsaFiles)
            {
                ProcessFilePath(filePath, ref meshesExist, ref texturesExist, filesDict);
            }
        }

        return new FaceGenScanResult(filesDict, meshesExist, texturesExist);
    }

    /// <summary>
    /// Helper method to parse a relative FaceGen file path and update the result collections.
    /// </summary>
    private static void ProcessFilePath(string filePath, ref bool meshesExist, ref bool texturesExist, Dictionary<string, HashSet<string>> filesDict)
    {
        // The loose-file and BSA caches key on '/' paths.
        string normalizedPath = filePath.Replace('\\', '/');

        // STRICT VALIDATION FIX:
        // 1. Identify file type
        bool isMesh = normalizedPath.EndsWith(".nif", StringComparison.OrdinalIgnoreCase);
        bool isTexture = normalizedPath.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);

        // 2. Enforce the required folder structure
        bool isValidMeshPath = isMesh && normalizedPath.Contains("meshes/actors/character/facegendata/facegeom", StringComparison.OrdinalIgnoreCase);
        bool isValidTexturePath = isTexture && normalizedPath.Contains("textures/actors/character/facegendata/facetint", StringComparison.OrdinalIgnoreCase);

        // If it doesn't match the strict criteria, ignore it immediately.
        if (!isValidMeshPath && !isValidTexturePath)
        {
            return;
        }

        // 3. Extract Plugin Name (Parent Directory)
        // We handle this via string manipulation on the normalized path to avoid FileInfo overhead/OS inconsistencies.
        // Expected structure: .../facegeom/PluginName.esp/00001234.nif
        string[] segments = normalizedPath.Split('/');
        if (segments.Length < 2)
        {
            return;
        }

        string pluginName = segments[segments.Length - 2];
        string fileId = Path.GetFileNameWithoutExtension(normalizedPath);

        if (string.IsNullOrWhiteSpace(pluginName) || string.IsNullOrWhiteSpace(fileId))
        {
            return;
        }

        // 4. Update flags and dictionary
        if (isValidMeshPath)
        {
            meshesExist = true;
        }

        if (isValidTexturePath)
        {
            texturesExist = true;
        }

        if (!filesDict.TryGetValue(pluginName, out HashSet<string>? set))
        {
            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            filesDict[pluginName] = set;
        }
        set.Add(fileId);
    }
}
