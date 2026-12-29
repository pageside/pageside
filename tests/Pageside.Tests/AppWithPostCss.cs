using System.Text;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>A small app that has the packages that Tailwind's guide for PostCSS installs.</summary>
public abstract class AppWithPostCss() : SmallApp("postcss")
{
    private protected async Task<(string Css, ClientBuild Build)> BuildAsync(string page)
    {
        Write("Pages/Index.tsx", page);
        var build = await new ClientBuilder(App, isDevelopment: false).BuildAsync();
        return (CssOf(build), build);
    }

    private protected static async Task<string> BuildAsync(ClientBuilder builder) => CssOf(await builder.BuildAsync());

    private static string CssOf(ClientBuild build) => Encoding.UTF8.GetString(build.Files[Assert.Single(build.Pages["Index"].Styles)]);
}
