using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Pageside.Engine;

namespace Pageside.Build;

/// <summary>What the web functions in packages/client/engine.ts need from .NET.</summary>
internal static class WebFunctions
{
    /// <summary>Letters in names from the whole world, such as räksmörgås.se. Browsers allow those that are newer than .NET too.</summary>
    private static readonly IdnMapping s_domains = new() { AllowUnassigned = true };

    /// <param name="engine">An engine that hasn't run anything yet.</param>
    /// <param name="log">Gets what the pages write in the console, with <c>error</c>, <c>warn</c> or <c>info</c> first.</param>
    public static void AddTo(JsEngine engine, Action<string, string> log)
    {
        engine.SetFunction("__pagesideLog", 2, a =>
        {
            log(Runtime.ToStr(a[0]), Runtime.ToStr(a[1]));
            return null;
        });
        engine.SetFunction("__pagesideRandom", 1, a => Encoding.Latin1.GetString(RandomNumberGenerator.GetBytes((int)Runtime.ToNumber(a[0]))));
        engine.SetFunction("__pagesideDomain", 1, a => ToAscii(Runtime.ToStr(a[0])));
    }

    /// <summary>Gives a name as it is on the network, such as xn--rksmrgs-5wao1o.se. It is empty if it can't be a name.</summary>
    private static string ToAscii(string name)
    {
        // The network has no names that are longer than 253. This takes four times as long for one that is twice as long, and can't be stopped.
        if (name.Length > 1000)
        {
            return "";
        }

        try
        {
            // The same letter can be written in more than one way.
            return s_domains.GetAscii(name.Normalize(NormalizationForm.FormKC)).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return "";
        }
    }
}
