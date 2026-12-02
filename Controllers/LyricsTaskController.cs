using Jellyfin.Plugin.FancyLyrics.LrcLib;
using MediaBrowser.Model.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FancyLyrics.Controllers;

/// <summary>The "Download best lyrics" task, for the settings page (administrators only).</summary>
[ApiController]
[Route("FancyLyrics/LyricsTask")]
[Authorize(Policy = "RequiresElevation")]
public sealed class LyricsTaskController : ControllerBase
{
    private readonly ITaskManager _taskManager;
    private readonly LyricsScanStore _store;

    public LyricsTaskController(ITaskManager taskManager, LyricsScanStore store)
    {
        _taskManager = taskManager;
        _store = store;
    }

    public sealed record TaskStatus(string? TaskId, string State, double? Progress, LyricsScanStore.RunSummary? LastRun, int TriggerCount);

    [HttpGet]
    public TaskStatus GetStatus()
    {
        var worker = Worker();
        return new TaskStatus(
            worker?.Id,
            worker?.State.ToString() ?? "Unknown",
            worker?.CurrentProgress,
            _store.LastRun,
            worker?.Triggers?.Count ?? 0);
    }

    [HttpPost("Run")]
    public ActionResult<TaskStatus> Run()
    {
        var worker = Worker();
        if (worker is null)
        {
            return NotFound();
        }

        if (worker.State == TaskState.Idle)
        {
            _taskManager.Execute(worker, new TaskOptions());
        }

        return Accepted(GetStatus());
    }

    [HttpPost("Cancel")]
    public TaskStatus Cancel()
    {
        var worker = Worker();
        if (worker is not null && worker.State == TaskState.Running)
        {
            _taskManager.Cancel(worker);
        }

        return GetStatus();
    }

    /// <summary>Forget which songs were checked, so the next run asks LRCLIB about every song again.</summary>
    [HttpPost("Forget")]
    public TaskStatus Forget()
    {
        _store.Clear();
        return GetStatus();
    }

    private IScheduledTaskWorker? Worker()
        => _taskManager.ScheduledTasks.FirstOrDefault(task => task.ScheduledTask.Key == DownloadBestLyricsTask.TaskKey);
}
