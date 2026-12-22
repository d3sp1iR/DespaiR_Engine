using DespaiR.Editor;

var launch = EditorLaunch.TryParse(args);
if (launch.Error is not null) HubLaunch.Report(launch.Error);

using var projectLock = OperatingSystem.IsWindows() && launch is { ProjectPath: { } path, Error: null }
    ? DespaiR.ProjectLock.Open(path) : null;
if (projectLock is not null)
{
    bool acquired;
    try { acquired = projectLock.WaitOne(0); }
    catch (AbandonedMutexException) { acquired = true; }
    if (!acquired)
    {
        HubLaunch.Report("Этот проект уже открыт в редакторе.");
        return;
    }
}

try
{
    using var game = new EditorGame(launch.ProjectPath, launch.Error);
    game.Run();
}
finally { projectLock?.ReleaseMutex(); }
