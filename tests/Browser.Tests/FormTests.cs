using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Browser.Tests;

/// <summary>Tests forms in csjsx, in the sample and with fields of all types.</summary>
public sealed class FormTests(BrowserFixture fixture)
{
    private const string Example =
        "a \"b\" <c>|\"x\" </textarea> y|True|-7|9007199254740993|1.5E-07|1.1|12.50|2026-12-27|07:05:00|2026-12-27 23:59:58|Bottom||0f8fad5b-d9cb-469f-a165-70867728950e|5";

    [Fact]
    public async Task What_the_server_does_not_accept_is_shown_at_the_field()
    {
        await using var context = await Context("Csjsx");
        var page = await Open(context, "/orders/new");
        var (customer, total, placed) = (page.GetByLabel("Kund"), page.GetByLabel("Summa"), page.GetByLabel("Datum"));

        await Click(page, "Spara");
        await Expect(customer).ToBeFocusedAsync();
        await Expect(customer).ToHaveAccessibleDescriptionAsync("Välj en kund.");
        await Expect(total).ToHaveAccessibleDescriptionAsync("Skriv en summa.");
        await Expect(total).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(placed).Not.ToHaveAttributeAsync("aria-invalid", "true");

        // It is forgotten when the field is changed, and the other one stays.
        await customer.SelectOptionAsync("Åkessons Bageri");
        await Expect(customer).ToHaveAccessibleDescriptionAsync("");
        await Expect(page.GetByText("Välj en kund.")).ToHaveCountAsync(0);
        await Expect(page.GetByText("Skriv en summa.")).ToBeVisibleAsync();

        // Only the method itself knows about this.
        await total.FillAsync("99.95");
        await placed.FillAsync("2026-12-01");
        await page.GetByLabel("Notering").FillAsync("Åk \"runt\"\n</textarea>");
        await Click(page, "Spara");
        await Expect(placed).ToBeFocusedAsync();
        await Expect(placed).ToHaveAccessibleDescriptionAsync("Kunden har redan en order med det datumet.");
        await Expect(customer).ToHaveValueAsync("Åkessons Bageri");
        await Expect(total).ToHaveValueAsync("99.95");

        await placed.FillAsync("2026-12-02");
        await Click(page, "Spara");
        await Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Ordern från Åkessons Bageri är sparad.");
        await Expect(customer).ToHaveValueAsync("");
        await Expect(total).ToHaveValueAsync("");
        await Expect(page.Locator("[aria-invalid], [role=alert]:visible")).ToHaveCountAsync(0);

        await page.GetByRole(AriaRole.Link, new() { Name = "Alla ordrar" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Row, new() { Name = "Åkessons Bageri 2 december 2026 Ny 99,95 kr Åk \"runt\" </textarea>" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_form_that_does_not_reach_the_server_can_be_sent_again()
    {
        await using var context = await Context("Csjsx");
        var page = await Open(context, "/orders/new");
        await page.GetByLabel("Kund").SelectOptionAsync("Boda Bygg");
        await page.GetByLabel("Summa").FillAsync("5");

        await context.SetOfflineAsync(true);
        await Click(page, "Spara");
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Det gick inte att spara. Försök igen.");

        await context.SetOfflineAsync(false);
        await Click(page, "Spara");
        await Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("Ordern från Boda Bygg är sparad.");
        await Expect(page.GetByRole(AriaRole.Alert)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task Fields_of_all_types_are_sent_as_they_are_written()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/fields");
        var page = visit.Page;
        var now = page.Locator("#now");

        await Click(page, "Send");
        await Expect(Answers(page)).ToHaveTextAsync([Example]);

        await page.GetByLabel("Text").FillAsync("");
        await page.GetByLabel("Note").FillAsync("");
        await page.GetByLabel("Yes").UncheckAsync();
        await page.GetByLabel("Count").FillAsync("40");
        await page.GetByLabel("Code").FillAsync("-9223372036854775808");
        await page.GetByLabel("Size").FillAsync("0.1");
        await page.GetByLabel("Weight").FillAsync("");
        await page.GetByLabel("Price").FillAsync("0.30");
        await page.GetByLabel("Day").FillAsync("2024-02-29");
        await page.GetByLabel("Clock").FillAsync("23:59");
        await page.GetByLabel("When").FillAsync("2027-01-02T03:04");
        await page.GetByLabel("Shelf").SelectOptionAsync("Top");
        await page.GetByLabel("Other").SelectOptionAsync("Bottom");
        await page.GetByLabel("Id").FillAsync("");
        await Expect(now).ToHaveTextAsync("80 0.30 Top 5");
        await page.Keyboard.PressAsync("Enter");
        await Expect(Answers(page)).ToHaveTextAsync(
            [Example, "|null|False|40|-9223372036854775808|0.1||0.30|2024-02-29|23:59:00|2027-01-02 03:04:00|Top|Bottom||5"]);

        // The form can be changed by the page, and go back to how it began.
        await Click(page, "Change");
        await Expect(page.GetByLabel("Yes")).ToBeCheckedAsync();
        await Expect(page.GetByLabel("Price")).ToHaveValueAsync("0.40");
        foreach (var button in (string[])["Undo", "Reset"])
        {
            await page.GetByLabel("Note").FillAsync("other");
            await page.GetByLabel("Yes").UncheckAsync();
            await Click(page, button);
            await Expect(now).ToHaveTextAsync("a \"b\" <c> -14 12.50 Bottom 5");
            await Expect(page.GetByLabel("Note")).ToHaveValueAsync("\"x\" </textarea>\ny");
            await Expect(page.GetByLabel("Yes")).ToBeCheckedAsync();
            await Expect(page.GetByLabel("Shelf")).ToHaveValueAsync("Bottom");
        }

        await Click(page, "Replace");
        await Expect(now).ToHaveTextAsync("new 6 Top 9");
        await Expect(page.GetByLabel("Text")).ToHaveValueAsync("new");
        await Expect(page.GetByLabel("Id")).ToHaveValueAsync("");
    }

    [Fact]
    public async Task What_is_not_about_a_field_is_shown_for_the_whole_form()
    {
        await using var context = await Context("Cases");
        var page = await Open(context, "/fields");
        var (price, alert) = (page.GetByLabel("Price"), page.GetByRole(AriaRole.Alert));
        var requests = 0;
        page.Request += (_, request) => requests += request.Method == "POST" ? 1 : 0;

        await Click(page, "Replace");
        await price.FillAsync("200");
        await Click(page, "Send");
        await Expect(price).ToHaveAccessibleDescriptionAsync("Between 0 and 100.");
        await Expect(alert).ToHaveTextAsync("The hidden one is wrong.");
        Assert.Equal(1, requests);

        // It can't be read as a number, so there is nothing to send.
        await price.FillAsync("many");
        await Click(page, "Send");
        await Expect(price).ToHaveAccessibleDescriptionAsync("It could not be sent.");
        await Expect(price).ToBeFocusedAsync();
        await Expect(alert).ToHaveCountAsync(0);
        Assert.Equal(1, requests);

        // Firefox keeps what is written when a page is loaded again.
        await page.GotoAsync("/fields");
        await page.GetByLabel("Text").FillAsync("crash");
        await Click(page, "Send");
        await Expect(alert).ToHaveTextAsync("It could not be sent.");
        await Expect(price).ToHaveAccessibleDescriptionAsync("");

        // An API can tell what is wrong in the same way.
        await page.GetByLabel("Text").FillAsync("api");
        await Click(page, "Send");
        await Expect(price).ToHaveAccessibleDescriptionAsync("Not 12.50.");
        await Expect(alert).ToHaveCountAsync(0);

        // The user is told about a mistake in the page too, and so is the console.
        var mistake = new TaskCompletionSource<string>();
        page.PageError += (_, error) => mistake.TrySetResult(error);
        await page.GetByLabel("Text").FillAsync("mistake");
        await Click(page, "Send");
        Assert.Contains("A mistake in the page.", await mistake.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        await Expect(alert).ToHaveTextAsync("It could not be sent.");
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Send" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_form_is_not_sent_again_until_there_is_an_answer()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/fields");
        var answer = new TaskCompletionSource();
        var requests = 0;
        await visit.Page.RouteAsync("**/Shop.Fill", async route =>
        {
            requests++;
            await answer.Task;
            await route.ContinueAsync();
        });

        await visit.Page.GetByLabel("Count").PressAsync("Enter");
        await visit.Button("Sending").ClickAsync();
        await visit.Page.GetByLabel("Count").PressAsync("Enter");
        answer.SetResult();

        await Expect(visit.Button("Send")).ToBeVisibleAsync();
        await Expect(Answers(visit.Page)).ToHaveTextAsync([Example]);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task A_form_that_is_sent_before_the_page_is_ready_is_not_lost()
    {
        var isSent = new TaskCompletionSource();
        await using var visit = await Visit.Open(fixture, "Cases", "/fields", async route =>
        {
            await isSent.Task;
            await route.ContinueAsync();
        });
        await visit.Page.GetByLabel("Text").FillAsync("early");
        await visit.Page.GetByLabel("Yes").UncheckAsync();
        await visit.Page.GetByLabel("Text").PressAsync("Enter");
        await visit.Button("Send").ClickAsync();
        isSent.SetResult();

        await Expect(Answers(visit.Page)).ToHaveTextAsync([Example.Replace("a \"b\" <c>", "early").Replace("True", "False")]);
        Assert.EndsWith("/fields", visit.Page.Url);
    }

    [Fact]
    public async Task A_number_can_be_written_one_letter_at_a_time()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/fields?start=empty");
        var weight = visit.Page.GetByLabel("Weight");

        // The browser says that the field is empty until there is a digit after the e.
        await weight.PressSequentiallyAsync("12e");
        Assert.True(await weight.EvaluateAsync<bool>("field => field.validity.badInput"));
        await weight.PressSequentiallyAsync("1");
        await Expect(weight).ToHaveValueAsync("12e1");

        await weight.PressAsync("Backspace");
        await visit.Button("Reset").ClickAsync();
        Assert.False(await weight.EvaluateAsync<bool>("field => field.validity.badInput"));
    }

    [Fact]
    public async Task Radio_buttons_choose_a_value_of_any_type()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/choices");
        var page = visit.Page;
        var (now, status) = (page.Locator("#now"), page.GetByRole(AriaRole.Status));
        await Expect(Radio(page, "Shelf", "Bottom")).ToBeCheckedAsync();
        await Expect(Radio(page, "Other", "None")).ToBeCheckedAsync();
        // 0.50 and 0.5 are the same amount.
        await Expect(Radio(page, "Share", "Half")).ToBeCheckedAsync();
        await Expect(page.GetByRole(AriaRole.Radio, new() { Checked = true })).ToHaveCountAsync(3);

        await page.GetByText("Two words").ClickAsync();
        await Radio(page, "Shelf", "Bottom").PressAsync("ArrowUp");
        await Radio(page, "Other", "Bottom").CheckAsync();
        await Radio(page, "Gift", "Yes").CheckAsync();
        await Radio(page, "Share", "All").CheckAsync();
        await Expect(now).ToHaveTextAsync("Top Bottom Two words yes 1");
        await visit.Button("Send").ClickAsync();
        await Expect(status).ToHaveTextAsync("Choices { Shelf = Top, Other = Bottom, Name = Two words, IsGift = True, Share = 100 }");

        // Only one in each group is chosen, whoever chooses it.
        await visit.Button("Change").ClickAsync();
        await Expect(Radio(page, "Gift", "No")).ToBeCheckedAsync();
        await Expect(page.GetByRole(AriaRole.Radio, new() { Checked = true })).ToHaveCountAsync(5);
        await visit.Button("Undo").ClickAsync();
        await Expect(now).ToHaveTextAsync("Bottom ? 0.50");
        await Expect(page.GetByRole(AriaRole.Radio, new() { Checked = true })).ToHaveCountAsync(3);
        await Expect(Radio(page, "Shelf", "Bottom")).ToBeCheckedAsync();
    }

    [Fact]
    public async Task An_error_about_radio_buttons_belongs_to_the_group()
    {
        await using var context = await Context("Cases");
        var page = await Open(context, "/choices");
        await Click(page, "Send");

        await Expect(Group(page, "Other")).ToHaveAccessibleDescriptionAsync("Choose another.");
        await Expect(Group(page, "Other")).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(Group(page, "Gift")).ToHaveAccessibleDescriptionAsync("Yes or no?");
        await Expect(Group(page, "Shelf")).ToHaveAccessibleDescriptionAsync("");
        // The one that is chosen has the focus, as when the user comes there with Tab.
        await Expect(Radio(page, "Other", "None")).ToBeFocusedAsync();

        await Radio(page, "Other", "Top").CheckAsync();
        await Expect(page.GetByText("Choose another.")).ToHaveCountAsync(0);
        await Click(page, "Send");
        await Expect(Radio(page, "Name", "Åsa")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task A_radio_button_that_is_chosen_before_the_page_is_ready_is_not_lost()
    {
        var isChosen = new TaskCompletionSource();
        await using var visit = await Visit.Open(fixture, "Cases", "/choices", async route =>
        {
            await isChosen.Task;
            await route.ContinueAsync();
        });
        await Radio(visit.Page, "Shelf", "Top").CheckAsync();
        await Radio(visit.Page, "Name", "100%").CheckAsync();
        isChosen.SetResult();

        await Expect(visit.Page.Locator("#now")).ToHaveTextAsync("Top 100% ? 0.50");
        await Expect(Radio(visit.Page, "Shelf", "Top")).ToBeCheckedAsync();
    }

    private static ILocator Group(IPage page, string name) => page.GetByRole(AriaRole.Radiogroup, new() { Name = name });

    private static ILocator Radio(IPage page, string group, string name) => Group(page, group).GetByRole(AriaRole.Radio, new() { Name = name });

    private static ILocator Answers(IPage page) => page.GetByRole(AriaRole.Listitem);

    private static Task Click(IPage page, string button) =>
        page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync();

    private static async Task<IPage> Open(IBrowserContext context, string path)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        return page;
    }

    /// <summary>For pages where the browser tells about requests that fail, as it should.</summary>
    private async Task<IBrowserContext> Context(string app)
    {
        var context = await fixture.Browser.NewContextAsync(new()
        {
            BaseURL = fixture.Apps[app],
            ExtraHTTPHeaders = new Dictionary<string, string> { [Visit.Header] = Guid.NewGuid().ToString() },
        });
        context.SetDefaultTimeout(BrowserFixture.Timeout);
        return context;
    }
}
