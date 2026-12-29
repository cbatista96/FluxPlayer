using FluxPlayer.Models;
using FluxPlayer.Services;

namespace FluxPlayer.ViewModels;

public partial class MainViewModel
{
    // Entries that failed since the last source that played, so a list of broken files ends instead of going round.
    private HashSet<MediaItem> _failedInRow = new();

    /// <summary>Finds the reason of a failure and, unless it is being retried, marks the entry and continues with the next one.</summary>
    private async Task HandleFailureAsync(long generation, bool canRetry)
    {
        if (CurrentItem is not { } item) return;
        string reason = await PlaybackFailure.DescribeAsync(item.FilePath);
        // Stopping or choosing another entry in the meantime wins.
        if (_shuttingDown || generation != _mediaService.TransportGeneration) return;
        if (canRetry)
        {
            var failure = new PlaybackFailedEventArgs(reason);
            PlaybackFailed?.Invoke(this, failure);
            if (failure.Retrying) return;
        }
        SkipFailedItem(item, reason);
    }

    // A failure never stops the list, whatever the end-of-file setting is.
    private void SkipFailedItem(MediaItem item, string reason)
    {
        FinishHistory("Error");
        CheckpointSpoken(clear: true);
        ErrorOccurred?.Invoke(this, "Unable to play the file");
        item.Error = reason;
        _failedInRow.Add(item);
        if (StopAfterCurrent)
        {
            StopAfterCurrent = false;
            Stop();
            SleepTimerFired?.Invoke(this, EventArgs.Empty);
            return;
        }
        // PlayAt starts a new row, so the entries already skipped are put back after it.
        var failed = _failedInRow;
        bool continued = TryPlayQueued();
        if (!continued && NextPlayable(failed) is var next and >= 0)
        {
            PlayAt(next);
            continued = true;
        }
        if (continued) _failedInRow = failed;
        else if (RepeatMode != RepeatMode.None || Shuffle || !TryRelatedAutoplay()) Stop();
    }

    private int NextPlayable(HashSet<MediaItem> failed)
    {
        if (Shuffle)
        {
            var left = Enumerable.Range(0, Playlist.Count).Where(index => !failed.Contains(Playlist[index])).ToArray();
            return left.Length == 0 ? -1 : left[Random.Shared.Next(left.Length)];
        }
        // Repeating one broken entry is not possible, so the list goes on, and starts again if it repeats.
        int count = RepeatMode == RepeatMode.None ? Playlist.Count - CurrentIndex - 1 : Playlist.Count - 1;
        for (int step = 1; step <= count; step++)
        {
            int index = (CurrentIndex + step) % Playlist.Count;
            if (!failed.Contains(Playlist[index])) return index;
        }
        return -1;
    }

    private void ClearFailures()
    {
        if (_failedInRow.Count > 0) _failedInRow = new();
        if (CurrentItem is { HasError: true } item) item.Error = "";
    }
}
