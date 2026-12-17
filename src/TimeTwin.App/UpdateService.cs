using TimeTwin.Core.Services;
using Velopack;
using Velopack.Sources;

namespace TimeTwin.App;

internal enum UpdateStatus
{
    NotInstalled,
    UpToDate,
    Available,
    Failed,
}

internal sealed record UpdateResult(UpdateStatus Status, string? Version = null);

/// <summary>
/// The optional update check (spec section 16). It is the only network call in the app, and it runs
/// only when the setting is on. The automatic check only shows a notification. The user approves each install.
/// </summary>
internal sealed class UpdateService(IDiagnostics diagnostics) : IDisposable
{
    public const string RepositoryUrl = "https://github.com/EvanBasalik/TimeTwin";
    private static readonly TimeSpan Interval = TimeSpan.FromDays(1);
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(2);

    private readonly UpdateManager _manager = new(new GithubSource(RepositoryUrl, null, false, null));
    private readonly CancellationTokenSource _stop = new();
    private UpdateInfo? _pending;

    public void Start(Func<bool> enabled, Action<string> onAvailable)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(FirstDelay, _stop.Token).ConfigureAwait(false);
                while (!_stop.IsCancellationRequested)
                {
                    if (enabled())
                    {
                        var result = await CheckAsync().ConfigureAwait(false);
                        if (result.Status == UpdateStatus.Available && result.Version is not null)
                        {
                            onAvailable(result.Version);
                        }
                    }

                    await Task.Delay(Interval, _stop.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    public async Task<UpdateResult> CheckAsync()
    {
        if (!_manager.IsInstalled)
        {
            return new UpdateResult(UpdateStatus.NotInstalled);
        }

        try
        {
            _pending = await _manager.CheckForUpdatesAsync().ConfigureAwait(false);
            diagnostics.Event(_pending is null ? "The update check found no update." : "The update check found an update.");
            return _pending is null
                ? new UpdateResult(UpdateStatus.UpToDate)
                : new UpdateResult(UpdateStatus.Available, _pending.TargetFullRelease.Version.ToString());
        }
        catch (Exception ex)
        {
            diagnostics.Error("The update check failed.", ex);
            return new UpdateResult(UpdateStatus.Failed);
        }
    }

    /// <summary>Downloads the update that the last check found, then restarts the app. Returns false on a failure.</summary>
    public async Task<bool> DownloadAndRestartAsync()
    {
        if (_pending is null)
        {
            return false;
        }

        try
        {
            await _manager.DownloadUpdatesAsync(_pending).ConfigureAwait(false);
            _manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease);
            return true;
        }
        catch (Exception ex)
        {
            diagnostics.Error("The update download failed.", ex);
            return false;
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
