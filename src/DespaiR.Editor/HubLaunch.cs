using System.IO.Pipes;
using System.Text;

namespace DespaiR.Editor;

internal static class HubLaunch
{
    internal static void Report(string? error)
    {
        var channel = Environment.GetEnvironmentVariable("DESPAIR_HUB_LAUNCH_PIPE");
        if (string.IsNullOrEmpty(channel)) return;
        try
        {
            using var pipe = new NamedPipeClientStream(".", channel, PipeDirection.Out);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe, new UTF8Encoding(false));
            writer.WriteLine(error?.ReplaceLineEndings(" ") ?? "OK");
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { }
    }
}
