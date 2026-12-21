using System.IO;

namespace DeltaruneMusic;

internal sealed partial class PlaybackEngine
{
    private static readonly TimeSpan NavigationFadeDuration = TimeSpan.FromMilliseconds(250);
    private NavigationArea navigationPlayback;
    private TrackPlayer? fadingMenuTrack;
    private bool navigationFadePending;
    private string? fadingMenuPath;

    private bool PlayNavigationAudio()
    {
        var area = battle.Area;
        if (area == NavigationArea.None)
        {
            if (navigationPlayback != NavigationArea.None)
            {
                ReleaseMenuFade();
                track.Pause();
            }
            else
                track.Stop();
            return false;
        }

        var path = settings.GetNavigationPlaybackTrack(area);
        if (navigationPlayback == NavigationArea.None)
            ReleaseMenuFade();
        else if (navigationFadePending && fadingMenuTrack is { Available: true } previous &&
                 string.Equals(path, fadingMenuPath, StringComparison.OrdinalIgnoreCase))
        {
            // The user returned before the next decoder opened. Keep the current position.
            AdoptTrack(previous, fadingMenuPath);
            fadingMenuTrack = null;
            fadingMenuPath = null;
            navigationFadePending = false;
        }
        else if (!navigationFadePending && area != navigationPlayback && track.Available &&
                 !string.Equals(path, loadedTrack, StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            MoveTrackToFade();
            navigationFadePending = true;
        }

        if (string.IsNullOrEmpty(path) || !LoadTrack(path))
        {
            ReleaseMenuFade();
            track.Stop();
            navigationPlayback = NavigationArea.None;
            return false;
        }

        if (navigationFadePending)
        {
            // Keep the old section audible while the next decoder opens.
            if (track.Ready)
            {
                fadingMenuTrack?.FadeOutAndDispose(NavigationFadeDuration);
                track.FadeIn(NavigationFadeDuration);
                navigationFadePending = false;
            }
        }
        else
        {
            if (navigationPlayback == NavigationArea.None)
                track.Stop();
            track.Play();
        }

        navigationPlayback = area;
        ShowState(area switch
        {
            NavigationArea.Party => "NavParty",
            NavigationArea.Shop => "NavShop",
            _ => "NavMenu"
        });
        return true;
    }

    private void FadeMenuForFight()
    {
        if (navigationFadePending)
        {
            // The old section is still audible. The new decoder never began playing.
            track.Dispose();
            loadedTrack = null;
            navigationFadePending = false;
        }
        else
            MoveTrackToFade();

        fadingMenuTrack?.FadeOutAndDispose(TimeSpan.FromMilliseconds(500));
        navigationPlayback = NavigationArea.None;
    }

    private void MoveTrackToFade()
    {
        ReleaseMenuFade();
        fadingMenuTrack = track;
        fadingMenuPath = loadedTrack;
        fadingMenuTrack.Error -= OnTrackError;

        track = new TrackPlayer { Volume = settings.Volume };
        track.Error += OnTrackError;
        loadedTrack = null;
    }

    private void ReleaseMenuFade()
    {
        fadingMenuPath = null;
        fadingMenuTrack?.Dispose();
        fadingMenuTrack = null;
        navigationFadePending = false;
    }
}
