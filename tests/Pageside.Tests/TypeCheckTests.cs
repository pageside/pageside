using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Checks the types of small apps, with the npm packages of the sample app.</summary>
public sealed class TypeCheckTests() : SmallApp("react")
{
    private const string Config = """
        { "compilerOptions": { "jsx": "react-jsx", "module": "esnext", "moduleResolution": "bundler", "strict": true, "allowImportingTsExtensions": true, "noEmit": true }, "include": ["Pages"] }
        """;

    private const string Models = """
        // Made from the view models in C# when the app runs in Development. Changes in this file are lost.

        /** The view model of Pages/Home/Index.tsx. */
        export type HomeIndex = {
          orders: string[]
        }

        /** The view model of Pages/Orders/Index.tsx. */
        export type OrdersIndex = {
          customer: Customer
        }

        export type Customer = {
          name: string
        }
        """;

    private const string Home = "import type { HomeIndex } from '../models.ts'\nexport default ({ orders }: HomeIndex) => <p>{orders.length}</p>";

    [Fact]
    public async Task A_page_has_to_take_its_own_view_model()
    {
        Write("Pages/Home/Index.tsx", Home);
        Write("Pages/Orders/Index.tsx", Home);

        var errors = await CheckAsync();

        Assert.StartsWith("Pages/Orders/Index.tsx(2,1): error TS2741: The page is given the view model OrdersIndex, which isn't what it takes. Property 'orders' is missing", errors);
        Assert.Single(errors.Split('\n'));
    }

    [Theory]
    [InlineData("export default () => <p />")]
    [InlineData("export default function Index(props: { customer: { name: string }, more?: number }) { return <p>{props.customer.name}</p> }")]
    [InlineData("import { memo } from 'react'\nconst Index = (props: { customer: { name: string } }) => <p>{props.customer.name}</p>\nexport { Index as default, memo }")]
    [InlineData("import { memo } from 'react'\nexport default memo((props: { customer: { name: string } }) => <p>{props.customer.name}</p>)")]
    [InlineData("import { Component } from 'react'\nexport default class extends Component<{ customer: { name: string } }> { render() { return <p>{this.props.customer.name}</p> } }")]
    [InlineData("export default (props: any) => <p>{props.nothing}</p>")]
    public async Task A_page_can_be_written_in_any_way(string page)
    {
        Write("Pages/Home/Index.tsx", Home);
        Write("Pages/Orders/Index.tsx", page);

        Assert.Equal("", await CheckAsync());
    }

    [Fact]
    public async Task Other_errors_are_only_told_once()
    {
        Write("Pages/Home/Index.tsx", Home);
        Write("Pages/Orders/Index.tsx", "export default () => <p>{(1).nothing}</p>");

        var errors = await CheckAsync();

        Assert.StartsWith("Pages/Orders/Index.tsx(1,30): error TS2339: ", errors);
        Assert.Single(errors.Split('\n'));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("export function Index() { return <p /> }")]
    public async Task A_view_model_has_to_have_a_page(string? page)
    {
        Write("Pages/Home/Index.tsx", Home);
        if (page is not null)
        {
            Write("Pages/Orders/Index.tsx", page);
        }

        Assert.StartsWith(
            "Pages/models.ts(9,1): error : The view model OrdersIndex is for Pages/Orders/Index.tsx, which is missing or has no default export.",
            await CheckAsync());
    }

    // models.ts has the type until the app starts the next time.
    [Fact]
    public async Task The_page_can_have_been_moved_to_C()
    {
        Write("Pages/Home/Index.tsx", Home);
        Write("Pages/Orders/Index.csjsx", "");

        Assert.Equal("", await CheckAsync());
    }

    private async Task<string> CheckAsync()
    {
        Write("tsconfig.json", Config);
        Write("Pages/models.ts", Models);
        await new PackageInstaller(App).InstallAsync(isLocked: true);
        return await TypeCheck.RunAsync(App, TestContext.Current.CancellationToken);
    }
}
