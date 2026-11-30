using NPC2.Core.Models;
using NPC2.Core.Services;

namespace NPC2.Gui.Services.CharacterViewerHost;

/// <summary>
/// Parallel to <see cref="GeneratedMugshotTracker"/> but for the
/// <see cref="Settings.CachedFaceFinderPaths"/> bucket — the cache that
/// drives "Delete Cached FaceFinder Images" Fast mode. The two caches are
/// deliberately disjoint: FaceFinder downloads must NOT be deleted by
/// "Delete All Auto-Generated Mugshots" and vice versa, so each pipeline
/// records into its own bucket.
///
/// Like the generated tracker, every Add / Remove fires
/// <see cref="ISettingsSaveRequester.RequestThrottledSave"/> so the cache persists
/// within ~1.5 s of the file write — independent of whether the app
/// exits cleanly. <see cref="TrackIfFileExists"/> closes the partial-write
/// gap when a download is cancelled or errors mid-write.
/// </summary>
public sealed class FaceFinderCacheTracker
{
    private readonly Settings _settings;
    private readonly Lazy<ISettingsSaveRequester> _saveRequester;

    public FaceFinderCacheTracker(Settings settings, Lazy<ISettingsSaveRequester> saveRequester)
    {
        _settings = settings;
        _saveRequester = saveRequester;
    }

    public void Track(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (_settings.CachedFaceFinderPaths.Add(path))
        {
            RequestSave();
        }
    }

    public void TrackIfFileExists(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (System.IO.File.Exists(path))
        {
            Track(path);
        }
    }

    public void Untrack(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (_settings.CachedFaceFinderPaths.Remove(path))
        {
            RequestSave();
        }
    }

    private void RequestSave() => _saveRequester.Value.RequestThrottledSave();
}
