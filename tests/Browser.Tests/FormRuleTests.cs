using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace Browser.Tests;

/// <summary>Tests the rules of a form that the browser checks before the server does.</summary>
public sealed class FormRuleTests(BrowserFixture fixture)
{
    [Fact]
    public async Task A_form_is_not_sent_as_long_as_something_is_wrong()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/sign-up");
        var page = visit.Page;
        var requests = 0;
        page.Request += (_, request) => requests += request.Method == "POST" ? 1 : 0;

        await visit.Button("Send").ClickAsync();
        await Says(page, "Mail", "The E-mail field is required.");
        await Says(page, "Password", "From 4 to 20 letters.");
        await Says(page, "Again", "");
        await Says(page, "Age", "Enter your age.");
        await Says(page, "Agree", "You have to agree.");
        await Expect(page.GetByLabel("Mail")).ToBeFocusedAsync();
        await Expect(page.GetByLabel("Mail")).ToHaveAttributeAsync("aria-invalid", "true");

        // An error goes away as soon as it is right, and not before.
        await page.GetByLabel("Mail").PressSequentiallyAsync("a@");
        await Says(page, "Mail", "The E-mail field is not a valid e-mail address.");
        await page.GetByLabel("Mail").PressSequentiallyAsync("b");
        await Says(page, "Mail", "");
        await page.GetByLabel("Password").FillAsync("secret");
        await Says(page, "Password", "");
        await page.GetByLabel("Age").FillAsync("17");
        await Says(page, "Age", "The field Age must be between 18 and 120.");
        await page.GetByLabel("Age").FillAsync("18");
        await page.GetByLabel("Agree").CheckAsync();
        await Says(page, "Agree", "");

        // Nobody has looked at this one since it became wrong.
        await visit.Button("Send").ClickAsync();
        await Says(page, "Again", "Not the same.");
        await Expect(page.GetByLabel("Again")).ToBeFocusedAsync();

        // It is about two fields, so it can be right because of the other one.
        await page.GetByLabel("Again").FillAsync("secrets");
        await Says(page, "Again", "Not the same.");
        await page.GetByLabel("Password").FillAsync("secrets");
        await Says(page, "Again", "");

        // This isn't a field in the form, so the browser tells in its own way.
        await visit.Button("Send").ClickAsync();
        await Expect(page.GetByLabel("Own")).ToBeFocusedAsync();
        Assert.Equal(0, requests);
        await page.GetByLabel("Own").FillAsync("x");
        await page.GetByLabel("Code").FillAsync("ABC");
        await page.Keyboard.PressAsync("Enter");
        await Expect(page.GetByRole(AriaRole.Status)).ToHaveTextAsync("a@b 18");
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task A_field_is_checked_when_the_user_is_done_with_it()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/sign-up");
        var page = visit.Page;
        var password = page.GetByLabel("Password");

        // One that the user only goes through isn't wrong yet.
        await page.GetByLabel("Mail").FocusAsync();
        await visit.Press("Tab");
        await Expect(password).ToBeFocusedAsync();
        await page.Keyboard.TypeAsync("abc");
        await Says(page, "Password", "");
        await visit.Press("Tab");
        await Says(page, "Password", "From 4 to 20 letters.");
        await Says(page, "Mail", "");

        // After that it isn't wrong again until the next time.
        await password.PressSequentiallyAsync("d");
        await Says(page, "Password", "");
        await password.PressAsync("Backspace");
        await page.GetByLabel("Mail").ClickAsync();
        await Says(page, "Password", "From 4 to 20 letters.");

        await visit.Button("Undo").ClickAsync();
        await Says(page, "Password", "");
        await Expect(password).ToHaveValueAsync("");
    }

    [Fact]
    public async Task An_error_does_not_move_a_button_while_it_is_clicked()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/sign-up");
        var page = visit.Page;
        await page.GetByLabel("Password").FillAsync("abc");
        var button = (await visit.Button("Clicked 0").BoundingBoxAsync())!;

        await page.Mouse.MoveAsync(button.X + button.Width / 2, button.Y + 2);
        await page.Mouse.DownAsync();
        // Long enough for anything that is going to happen.
        await page.EvaluateAsync("() => new Promise(done => setTimeout(done, 100))");
        await Says(page, "Password", "");
        await page.Mouse.UpAsync();

        await Expect(visit.Button("Clicked 1")).ToBeVisibleAsync();
        await Says(page, "Password", "From 4 to 20 letters.");
        Assert.NotEqual(button.Y, (await visit.Button("Clicked 1").BoundingBoxAsync())!.Y);
    }

    [Fact]
    public async Task What_the_browser_finds_itself_is_shown_in_the_same_way()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/sign-up");
        var page = visit.Page;
        var (age, seats) = (page.GetByLabel("Age"), page.GetByLabel("Seats"));

        // There is something there, so it isn't that it is missing.
        await age.PressSequentiallyAsync("12e");
        await visit.Press("Tab");
        await Expect(age).ToHaveAttributeAsync("aria-invalid", "true");
        await Expect(age).Not.ToHaveAccessibleDescriptionAsync("Enter your age.");
        await Expect(age).ToHaveAccessibleDescriptionAsync(await age.EvaluateAsync<string>("field => field.validationMessage"));
        await age.FillAsync("");
        await Says(page, "Age", "Enter your age.");

        await seats.FillAsync("");
        await visit.Press("Tab");
        await Expect(seats).ToHaveAccessibleDescriptionAsync(await seats.EvaluateAsync<string>("field => field.validationMessage"));
        await seats.FillAsync("2");
        await Says(page, "Seats", "");
    }

    [Fact]
    public async Task The_server_checks_the_rest()
    {
        // The browser tells about the answer, as it should.
        await using var context = await fixture.Browser.NewContextAsync(new() { BaseURL = fixture.Apps["Cases"] });
        context.SetDefaultTimeout(BrowserFixture.Timeout);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/sign-up");
        foreach (var (label, text) in new[] { ("Mail", "a@b"), ("Password", "secret"), ("Again", "secret"), ("Age", "40"), ("Code", "abc"), ("Own", "x") })
        {
            await page.GetByLabel(label).FillAsync(text);
        }

        await page.GetByLabel("Agree").CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Send" }).ClickAsync();
        await Says(page, "Code", "Three large letters.");
        await Expect(page.GetByLabel("Code")).ToBeFocusedAsync();

        // The user has done nothing about it yet.
        await page.Keyboard.PressAsync("Tab");
        await page.GetByLabel("Mail").FillAsync("a");
        await page.GetByLabel("Age").FocusAsync();
        await Says(page, "Mail", "The E-mail field is not a valid e-mail address.");
        await Says(page, "Code", "Three large letters.");
        await page.GetByLabel("Code").FillAsync("abcd");
        await Says(page, "Code", "");
    }

    [Fact]
    public async Task A_form_that_is_not_for_the_server_has_rules_too()
    {
        await using var visit = await Visit.Open(fixture, "Cases", "/sign-up");
        foreach (var name in (string[])["First", "Second"])
        {
            var form = visit.Page.GetByRole(AriaRole.Form, new() { Name = name });
            var text = form.GetByLabel("Text");
            await text.FillAsync("too long");
            await text.PressAsync("Enter");
            await Expect(text).ToHaveAccessibleDescriptionAsync("At most 5 letters.");
            await text.FillAsync("short");
            await text.PressAsync("Enter");
            await Expect(form).ToContainTextAsync("Saved short");
        }
    }

    private static Task Says(IPage page, string label, string error) => Expect(page.GetByLabel(label)).ToHaveAccessibleDescriptionAsync(error);
}
