using System.Diagnostics;

namespace Skua.Core.Utils;

public class Link
{
    public static void OpenBrowser(string link)
    {
        ProcessStartInfo ps = OperatingSystem.IsWindows() ? new("explorer", link) : new(link);
        ps.UseShellExecute = true;
        ps.Verb = "open";
        Process.Start(ps);
    }
}