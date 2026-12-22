using System.Security.Cryptography;
using System.Text;

namespace DespaiR;

internal static class ProjectLock
{
    internal static Mutex Open(string path) => new(false,
        @"Local\DespaiR.Editor.Project." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))));
}
