using System;
using BattleLab.Research;

public static partial class Program
{
    public static void Main(string[] args)
    {
        if (args.Length == 3)
        {
            Console.WriteLine(Run(args[0], args[1], args[2]));
        }
    }

#if C22_BROWSER
    [System.Runtime.InteropServices.JavaScript.JSExport]
#endif
    public static string Run(string kind, string argument, string payload) =>
        C22Probe.run(kind, argument, payload);
}
