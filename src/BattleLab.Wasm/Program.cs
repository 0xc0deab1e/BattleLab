using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

using BattleLab.Runtime;

[assembly: SupportedOSPlatform("browser")]

namespace BattleLab.Wasm;

public static partial class Exports
{
    private static readonly RuntimeSession Session = new();

    [JSExport]
    public static string Handle(string request)
    {
        return Session.Handle(request);
    }

    public static void Main() { }
}
