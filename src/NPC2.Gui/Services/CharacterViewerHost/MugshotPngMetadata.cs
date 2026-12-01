using System.Diagnostics;
using Hjg.Pngcs;
using Hjg.Pngcs.Chunks;
using NPC2.Core.Services;

namespace NPC2.Gui.Services.CharacterViewerHost;

/// <summary>
/// Reads and writes the "Parameters" tEXt chunk that marks a mugshot as
/// auto-generated and carries the metadata needed for staleness detection.
/// The renderer writes it through <see cref="InjectParameters"/> after its PNG
/// output is on disk.
/// </summary>
public static class MugshotPngMetadata
{
    public const string ParametersKey = "Parameters";

    /// <summary>Reads the "Parameters" text chunk from a PNG, or returns null
    /// if absent / the file is unreadable.</summary>
    public static string? TryRead(string pngPath)
    {
        if (string.IsNullOrWhiteSpace(pngPath) || !AppFiles.FileExists(pngPath))
        {
            return null;
        }

        var sw = Stopwatch.StartNew();
        int tid = Environment.CurrentManagedThreadId;
        string label = Path.GetFileName(pngPath);
        try
        {
            using FileStream fs = AppFiles.OpenRead(pngPath);
            var pngr = new PngReader(fs);
            pngr.ChunkLoadBehaviour = ChunkLoadBehaviour.LOAD_CHUNK_ALWAYS;
            pngr.ReadSkippingAllRows();
            string? value = pngr.GetMetadata()?.GetTxtForKey(ParametersKey);
            pngr.End();
            long elapsed = sw.ElapsedMilliseconds;
            // Only log slow reads to avoid drowning the trace stream — anything
            // over ~10ms on the UI thread is enough to start adding visible jitter.
            if (elapsed > 10)
            {
                Trace($"TryRead tid={tid} png={label} elapsed={elapsed}ms hasParams={value != null}");
            }
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
        catch (Exception ex)
        {
            Trace($"TryRead tid={tid} png={label} FAILED elapsed={sw.ElapsedMilliseconds}ms err={ex.Message}");
            return null;
        }
    }

    private static void Trace(string message)
    {
        Debug.WriteLine($"[MugshotPngMetadata] {message}");
        System.Diagnostics.Trace.WriteLine($"[MugshotPngMetadata] {message}");
    }

    /// <summary>
    /// Rewrites the PNG at <paramref name="pngPath"/> so the "Parameters"
    /// tEXt chunk holds <paramref name="parametersJson"/>. Pixels are preserved;
    /// optional ancillary chunks (pHYs, gAMA, etc.) are dropped — the offscreen
    /// renderer doesn't write any of them so there's nothing meaningful to
    /// carry forward.
    /// </summary>
    public static void InjectParameters(string pngPath, string parametersJson)
    {
        if (string.IsNullOrWhiteSpace(pngPath) || !AppFiles.FileExists(pngPath))
        {
            throw new FileNotFoundException("PNG to inject metadata into not found.", pngPath);
        }

        ImageInfo imgInfo;
        int[][] scanlines;
        using (FileStream fsRead = AppFiles.OpenRead(pngPath))
        {
            var pngr = new PngReader(fsRead);
            imgInfo = pngr.ImgInfo;
            scanlines = new int[imgInfo.Rows][];
            for (int row = 0; row < imgInfo.Rows; row++)
            {
                ImageLine src = pngr.ReadRowInt(row);
                int[] copy = new int[src.Scanline.Length];
                Array.Copy(src.Scanline, copy, src.Scanline.Length);
                scanlines[row] = copy;
            }
            pngr.End();
        }

        string tempPath = pngPath + ".tmp";
        try
        {
            using (FileStream fsWrite = AppFiles.Create(tempPath))
            {
                var pngw = new PngWriter(fsWrite, imgInfo);
                pngw.GetMetadata().SetText(ParametersKey, parametersJson);
                var line = new ImageLine(imgInfo);
                for (int row = 0; row < imgInfo.Rows; row++)
                {
                    Array.Copy(scanlines[row], line.Scanline, scanlines[row].Length);
                    pngw.WriteRow(line, row);
                }
                pngw.End();
            }
            AppFiles.DeleteFile(pngPath);
            AppFiles.Move(tempPath, pngPath);
        }
        catch
        {
            try { if (AppFiles.FileExists(tempPath)) { AppFiles.DeleteFile(tempPath); } } catch { /* best-effort */ }
            throw;
        }
    }
}
