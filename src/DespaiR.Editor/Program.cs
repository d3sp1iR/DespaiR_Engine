using DespaiR.Editor;

var launch = EditorLaunch.TryParse(args);
using var game = new EditorGame(launch.ProjectPath, launch.Error);
game.Run();
