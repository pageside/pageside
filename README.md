# Pageside

Ett ramverk för sidor i React, SolidJS eller C# på ASP.NET Core. C# äger routing och data, och komponenterna äger allt som
syns. En endpoint returnerar en viewmodel, och Pageside gör den till en sida som renderas på servern och sedan tas över
i webbläsaren.

Inget är publicerat på NuGet eller npm än.

```csharp
[Page("Orders/Index")]
public record OrdersIndex(IReadOnlyList<OrderRow> Orders);

app.MapPage("/orders", (OrderStore store) => new OrdersIndex(store.GetOrders()));
```

Typerna i `models.ts` skapas från viewmodellerna när appen körs.

```tsx
// Pages/Orders/Index.tsx
import type { OrdersIndex } from '../models.ts'

export default function Index({ orders }: OrdersIndex) {
  const [filter, setFilter] = useState('')
  …
}
```

Med csjsx skriver du även sidan i C#, med JSX:

```csharp
// Pages/Orders/Index.csjsx
public static class Index
{
    public static View Page(OrdersIndex model)
    {
        var filter = Signal("");
        return <main>
            <input value={filter} oninput={e => filter.Value = e.Value} />
            …
        </main>;
    }
}
```

## Kom igång

För sidor i C# räcker .NET 10 SDK:

```sh
dotnet run --project samples/Orders.Csjsx
```

För React och SolidJS behöver du även Node 22.18 eller senare. Node används bara för att bygga, inte i drift.

```sh
npm install
npm run build
dotnet run --project samples/Orders.React
```

Samma app finns med tre sorters sidor. Byt projekt i det sista kommandot för att starta en annan.

| Projekt | Sidorna skrivs i | Adress |
| --- | --- | --- |
| `samples/Orders.React` | React | http://localhost:5080/orders |
| `samples/Orders.Solid` | SolidJS | http://localhost:5081/orders |
| `samples/Orders.Csjsx` | C# med JSX | http://localhost:5082/orders |

### I en egen app

Det här fungerar när paketen är publicerade. Börja med en tom app, `dotnet new web`, och lägg till paketet för dina sidor.

| Sidorna skrivs i | NuGet | npm |
| --- | --- | --- |
| [C# med JSX](src/Pageside.Csjsx/README.md) | `Pageside.Csjsx` | |
| [React](src/react/README.md) | `Pageside.V8` | `@pageside/react` |
| [SolidJS](src/solid/README.md) | `Pageside.V8` | `@pageside/solid` |

Varje länk visar vad som ska stå i `Program.cs` och en första sida. Kopiera även `tsconfig.json` för React och SolidJS från
exempelappen, och det i dess `.csproj` som tar med `dist` när appen publiceras.

### Medan du utvecklar

Sidan ändras i webbläsaren när du sparar.

- **C#:** kör `dotnet watch --project samples/Orders.Csjsx`. Sidan laddas om, så det som är ifyllt försvinner.
- **React och SolidJS:** kör `npm run dev -w samples/Orders.React` i en terminal och
  `dotnet watch --project samples/Orders.React` i en annan. Öppna adressen till .NET-appen, inte den till Vite. React behåller
  det som är ifyllt.

Utan `npm run dev` används det senaste bygget.

### I editorn

I mappen `src/csjsx` finns ett tillägg till VS Code för `.csjsx`-filer. Det ger färger, förslag, felmarkeringar medan du
skriver, hovringstext, *Go to Definition*, *Find All References* och *Rename Symbol*, i både C#-koden och markupen. De tre
sista fungerar åt båda hållen, så ett namn som du ändrar i en `.cs`-fil ändras även i `.csjsx`-filerna.

Du behöver .NET 10 SDK, och C#-tillägget från Microsoft i version 11.9 eller senare. Kör sedan i `src/csjsx`:

```sh
npx @vscode/vsce package --skip-license
code --install-extension csjsx-0.0.0.vsix
```

Statusraden visar varför om det bara blir färger: håll pekaren över `{}` bredvid *C# JSX*. Mer står i *Output* under *C# JSX*.

Snabbkorrigeringar, hjälp med parametrar i metodanrop och formatering finns inte än.

I Visual Studio blir det bara färger. Kopiera `csjsx.tmLanguage.json` till `%userprofile%\.vs\Extensions\csjsx\Syntaxes`.
Skapa mapparna om de saknas, och öppna filen på nytt.

## Headless komponenter

Biblioteket Headless har det svåra i vanliga komponenter: tangentbord, fokus och det som skärmläsare behöver. Du skriver
markupen och CSS:en själv. Det är samma bibliotek i React, SolidJS och C#, och i csjsx skriver servern HTML:en utan JavaScript.

Varje komponent är ett objekt med attribut och händelser för sina delar, som du sprider ut på egna element.

```tsx
// React
import { useMenu } from '@pageside/headless/react'

const menu = useMenu()
<button {...menu.button}>Mer</button>
<div {...menu.list}>
  <button {...menu.item()} onClick={copy}>Kopiera</button>
  <button {...menu.item()} onClick={print}>Skriv ut</button>
</div>
```

```csharp
// csjsx
var menu = Headless.Menu();
<button {...menu.Button}>Mer</button>
<div {...menu.List}>
    <button {...menu.Item()} onclick={Copy}>Kopiera</button>
    <button {...menu.Item()} onclick={Print}>Skriv ut</button>
</div>
```

I SolidJS heter funktionen `createMenu` och finns i `@pageside/headless/solid`. Resten är likadant.

| Komponent | Delar | För |
| --- | --- | --- |
| `Menu` | `button`, `list`, `item()` | en knapp med saker att göra |
| `Listbox` | `label`, `button`, `list`, `option(värde)` | att välja ett värde i en lista, som `<select>` |
| `Combobox` | `label`, `input`, `button`, `list`, `option(värde)` | att söka bland värden. Visa de som passar med `query` |
| `Dialog` | `openButton`, `element`, `title`, `description`, `closeButton` | en dialog, eller en fråga med `isAlert` |
| `Popover` | `button`, `panel` | något som öppnas bredvid en knapp |
| `Tooltip` | `trigger`, `tip` | en kort förklaring |
| `Tabs` | `list`, `tab(värde)`, `panel(värde)` | flikar |
| `Disclosure` | `button`, `panel` | att visa och dölja något i sidan |
| `Sorting` | `header(kolumn)`, `button(kolumn)` | rubriker som sorterar en tabell |
| `Editable` | `button`, `input` | en text som blir ett fält när man vill ändra den |

I C# börjar delarna med stor bokstav. Alla exempelappar visar komponenterna på `/components`, utom de två sista som finns i
orderlistan på `/orders`.

Komponenten håller själv reda på om den är öppen och vad som är valt. Vill du äga det skickar du med det:

| | Öppen | Valt värde |
| --- | --- | --- |
| React | `useDialog({ isOpen, onOpenChange })` | `useListbox({ value, onChange })` |
| SolidJS | `createDialog({ isOpen, onOpenChange })` | `createListbox({ value, onChange })` |
| csjsx | `Headless.Dialog(isOpen)`, en `Signal<bool>` | `Headless.Listbox(value)`, en `Signal<string?>` |

I SolidJS är `isOpen` och `value` funktioner, som `createSignal` ger. Med `open()`, `close()` och `isOpen` styr du komponenten
från annan kod.

CSS:en utgår från attributen, till exempel `[role='menuitem']:focus`, `[aria-selected='true']` och `[data-active]` för
alternativet som Enter väljer i en combobox. Det som öppnas placerar du bredvid sin knapp så här:

```css
[popover] {
  inset: auto;
  margin: 4px 0;
  position-area: bottom span-right;
}
:popover-open { position-try-fallbacks: flip-block; }
```

Skriv `position-try-fallbacks` och `anchor-size()` under `:popover-open`, som ovan. Gäller de även det som är stängt visar
Safari inte sidan förrän all JavaScript har laddats.

### Tabeller

En tabell skriver du som en vanlig `<table>`. `Sorting` håller reda på kolumn och riktning, och du sorterar listan.

```tsx
const sorting = useSorting({
  defaultValue: { column: 'placed', isDescending: false },
  onChange: ({ column, isDescending }) => setOrders(sort(orders, column, isDescending)),
})
<th {...sorting.header('placed')}><button {...sorting.button('placed')}>Lagd</button></th>
```

`Editable` visar en knapp med texten, eller ett fält medan den ändras. Enter sparar, och det gör man även genom att gå vidare
med Tab eller ett klick. Escape ångrar. Vad som händer med värdet bestämmer du i `onSave`. I exemplet sparar
csjsx-sidan på servern. I React och SolidJS ändras bara sidan, så allt är som förut när den laddas om.

```tsx
const total = useEditable({ value: String(order.total), onSave: text => save({ ...order, total: Number(text) }) })
<td>
  {total.isEditing
    ? <input {...total.input} type="number" min="0" step="0.01" required aria-label="Summa" />
    : <button {...total.button}>{order.total} kr</button>}
</td>
```

```csharp
// csjsx
var sorting = Headless.Sorting("placed", onChange: (column, isDescending) =>
    orders.Value = Sort(orders.Value, column, isDescending));
var total = Headless.Editable(
    () => order.Total.Value.ToString(CultureInfo.InvariantCulture),
    text => Save(order, decimal.Parse(text, CultureInfo.InvariantCulture)));
```

- Fältets egna regler, som `required` och `min`, gäller. Det som inte är giltigt sparas inte, och fältet är kvar tills det är
  rättat eller ångrat.
- Ge fältet ett namn med `aria-label`, och skriv något på knappen även när värdet är tomt.
- Sortera i `onChange`, så ligger raderna still medan man ändrar i dem. Vill du att de flyttar sig direkt sorterar du i
  stället efter `column` och `isDescending` varje gång listan visas.
- En rad ska vara samma rad efter att den har ändrats, annars tappar den fokus. Använd `key` i React och `createStore` i
  SolidJS. I csjsx lägger du det som ändras i en `Signal`, som klassen `Order` i orderlistan.
- Orderlistan är skriven för mobilen först. CSS:en gör varje rad till ett kort, och `@container (min-width: …)` gör den till en
  tabell när den får plats. Det är samma HTML, så det är en tabell för skärmläsare i båda fallen.
- Filter behöver ingen komponent. Det är ett vanligt fält och `filter` eller `Where`.

### Bra att veta

- Rendera alltid elementet som öppnas, även när det är stängt. Webbläsaren döljer det. Innehållet kan du rendera när du vill.
- Ge inte `<dialog>` någon egen `display`, för då syns den även när den är stängd. Skriv `dialog[open]` i så fall.
- Ge inte delarna något eget `id`, för de hittar varandra genom sina id.
- I React ersätter en egen `onClick` komponentens på samma element. På `item()`, `option()` och `tab()` går det bra, för de har
  inga egna händelser.
- Värden är text. Använd id:t och slå upp resten.
- Undermenyer, val av flera värden och piltangenter mellan cellerna i en tabell finns inte än.
- Kryssrutor, radioknappar, reglage och dragspel finns redan i HTML, som `<input type="checkbox" role="switch">` och
  `<details name="…">`. De går att ge ett eget utseende med CSS och fungerar i formulär.

## Titel, beskrivning, ikon och språk

Det som sökmotorer och delade länkar visar skriver du i sidan. I csjsx har titeln ett eget element, och resten är vanlig HTML i
`<Head>`:

```csharp
<Title>{model.Name}</Title>
<Head>
    <meta name="description" content={model.Summary} />
    <meta property="og:image" content={model.ImageUrl} />
    <link rel="icon" href="/icon.svg" type="image/svg+xml" />
</Head>
```

- `<Title>` ändras när en signal gör det. Innehållet i `<Head>` skriver bara servern, så det får använda all C#, och det som bara
  behövs där skickas inte till webbläsaren.
- Alla komponenter på sidan kan ha en egen `<Head>`, och allt kommer med. Finns det flera `<Title>` gäller den sista.
- I React skriver du `<title>`, `<meta>` och `<link>` direkt i komponenten. I SolidJS använder du `<Title>`, `<Meta>` och
  `<Link>` från `@solidjs/meta`.
- En ikon för alla sidor behöver inget element. Lägg den som `wwwroot/favicon.ico` och anropa `app.UseStaticFiles()`.

Sidans språk, `lang` på `<html>`, är det som `UseRequestLocalization` har valt för besökaren. En app utan det anger språket med
`AddPageside(options => options.Language = "sv")`. Skärmläsare och sökmotorer använder det. Är en del av sidan på ett annat
språk sätter du `lang` på det elementet.

## Anropa servern från csjsx

Märk en klass med `[Server]` och ta emot den i `Page`. Metoderna körs på servern när sidan anropar dem, utan att du skriver
någon endpoint.

```csharp
// Pages/Orders/OrderActions.cs
[Server]
public class OrderActions(OrderStore store)
{
    public Task SetTotal(int id, [Range(0.0, 1_000_000.0, ErrorMessage = "Ogiltig summa.")] decimal total) => …
}

// Pages/Orders/Index.csjsx
public static View Page(OrdersIndex model, OrderActions actions)
{
    var error = Signal("");
    async Task Save(int id, decimal total)
    {
        try { await actions.SetTotal(id, total); }
        catch (HttpRequestException e) { error.Value = e.Message; }
    }
    …
}

// Program.cs
app.MapServerCalls();
```

**Skydda metoderna.** Den som når appen kan anropa dem med vilka värden som helst, och skyddet på sidan gäller inte dem. Sätt
`[Authorize]` på klassen eller metoden, och kontrollera att användaren får ändra just den order som `id` pekar på. Pageside
stoppar anrop från andra webbplatser, och metoder som ingen sida anropar går inte att nå.

- Attribut som `[Range]` och `[Required]` kontrolleras innan metoden körs, även inuti objekt och listor. Kasta
  `ValidationException` för det som du kontrollerar själv.
- Ett fel blir `HttpRequestException` i sidan. När ett värde är ogiltigt är `StatusCode` 400 och `Message` texten från
  attributet. Annars säger `Message` bara vilken statuskod det blev.
- Varje anrop får ett nytt objekt. Konstruktorn får appens tjänster, och `ClaimsPrincipal` eller `HttpContext` om den vill ha
  dem.
- Metoden ska returnera en `Task`. Bara det som sidan läser i svaret skickas till webbläsaren. Ett objekt som sidan skickar
  tillbaka till servern måste vara helt, så då skickas alla dess egenskaper.
- Andra attribut, som `[EnableRateLimiting]`, fungerar som på en endpoint. `app.MapServerCalls().RequireAuthorization()`
  gäller alla metoder.

### Formulär

Ett formulär skickas till en metod på servern, och det som servern säger är fel visas vid rätt fält.

```csharp
public record NewOrder(
    [Required(ErrorMessage = "Välj en kund.")] string Customer,
    [Required(ErrorMessage = "Skriv en summa.")] decimal? Total);

// I klassen OrderActions
public Task Add(NewOrder order) => …

// Pages/Orders/New.csjsx
var form = Form(new NewOrder("", null), "Det gick inte att spara. Försök igen.");
var total = form.Field(order => order.Total);
…
<form {...form.Element(actions.Add)}>
    <label {...total.Label}>Summa</label>
    <input {...total.Input} step="0.01" />
    <p {...total.Error}>{total.Message}</p>
    …
    <p {...form.Error}>{form.Message}</p>
    <button>{form.IsSending ? "Sparar…" : "Spara"}</button>
</form>
```

`Form` får det som fälten börjar med, och det som användaren får läsa när servern inte svarar eller något annat går fel. Hela
exemplet finns på `/orders/new` i `samples/Orders.Csjsx`.

- Det första fältet med fel får fokus, och felet är kopplat till fältet för skärmläsare. Det försvinner när man ändrar i
  fältet. Fel som inte hör till något fält på sidan hamnar i `form.Message`.
- Typen på fältet följer med från egenskapen. En `decimal` blir ett fält för tal, en `DateOnly` ett datum och en `bool` en
  kryssruta. `Input` passar även på `<select>` och `<textarea>`. Attribut som du själv skriver på elementet gäller före.
- Använd en typ som kan vara null, som `decimal?`, för ett fält som ska börja tomt. En `decimal` måste alltid vara ifylld, och
  det säger webbläsaren till om på sitt eget sätt.
- Regler som `required` och `maxlength` i HTML kontrollerar webbläsaren innan något skickas. Reglerna i C# kontrollerar
  servern alltid.
- Hittar metoden själv ett fel kastar den `ValidationException` med namnet på egenskapen:
  `new ValidationException(new ValidationResult("Kunden finns inte.", [nameof(order.Customer)]), null, null)`.
- Ge `Element` en egen metod om något ska hända efteråt. `form.Reset()` fyller i det som formuläret började med. Med
  `form.Value` och `total.Value` läser och ändrar du det som står i fälten.
- Fånga `HttpRequestException` i den metoden när du vill säga något särskilt, till exempel att användaren har blivit utloggad.
- Det går lika bra att skicka till ett API med `HttpClient`. Anropa `EnsureSuccessStatusCode`, så visas felen från
  `Results.ValidationProblem` vid fälten.
- Formuläret kräver JavaScript. Det som skickas innan sidan är redo sparas och skickas då.
- Radioknappar, filer och fält för rader i en lista har inget eget stöd än.

### HttpClient

För API:er som redan finns tar du emot en `HttpClient`:

```csharp
public static View Page(OrdersIndex model, HttpClient http)
…
var rates = await http.GetFromJsonAsync<List<Rate>>("/api/rates");
using var answer = await http.PostAsJsonAsync("/api/orders", order);
```

- `GetFromJsonAsync`, `GetStringAsync`, `GetAsync`, `PostAsJsonAsync`, `PutAsJsonAsync`, `PatchAsJsonAsync`, `DeleteAsync` och
  `ReadFromJsonAsync` finns, med adressen som text. Egna headers och filer finns inte än.
- Anropet görs av webbläsaren. Inloggningen följer med till den egna appen, och andra servrar måste tillåta sidan med CORS.
- JSON läses och skrivs som med `JsonSerializerOptions.Web`, och `decimal` och `long` blir exakta. `[JsonPropertyName]`,
  `[JsonIgnore]` och `JsonStringEnumConverter` på en enum följs, men inte andra egna converters.
- En `DateTime` i en sida vet inte om den är i UTC. Använd `DateTimeOffset` när det spelar roll.

### Vänta på svar

```csharp
Effect(async cancellation =>
{
    var text = filter.Value;
    await Task.Delay(300, cancellation);
    found.Value = await actions.Search(text, cancellation);
});
```

- När `filter` ändras avbryts det som pågår, även på servern. Här väntar sidan alltså tills man slutar skriva, och ett gammalt
  svar ersätter aldrig ett nyare.
- En `Effect` körs om när något ändras som den läste före sitt första `await`. Anropa även `OnCleanup` före det.
- En sida kan inte vänta medan den renderas. Hämta det som ska synas från början i endpointen.
- Visa att något pågår med en `Signal<bool>`, som i `tests/Csjsx.App/Pages/Waiting.csjsx`.

## Lägga ut en ny version

En sida kommer från den version av appen som visade den. När servrarna byts ut en i taget kan den be en server med en annan
version om sin JavaScript och CSS, och får då 404. Sidan syns men saknar utseende, och inget händer när man klickar.

Ge därför servrarna en mapp som de delar:

```csharp
builder.Services.AddPageside(options => options.SharedPath = "/mnt/pageside");
```

När en server startar lägger den sin versions filer där, och den hittar filerna från alla andra versioner. Det gäller React,
SolidJS och csjsx.

- Alla servrar ska kunna skriva i mappen, och den ska finnas kvar när en server byts ut. Det kan vara en volym eller en
  nätverksdisk. Om det inte går att skriva i den startar appen inte.
- Använd en egen mapp. Allt i den går att hämta från webben, och den som kan ändra i den bestämmer vad som körs hos besökarna.
- Pageside tar aldrig bort något ur mappen. En version av `samples/Orders.React` tar 270 kB.
- Den version som körs när du lägger till inställningen känner inte till mappen. Det fungerar åt båda håll från nästa gång.

En sida i csjsx som redan är öppen anropar den nya versionen av sina metoder på servern:

- Ge nya parametrar ett förvalt värde, som `Add(NewOrder order, bool isUrgent = false)`. Det gäller även i records. Annars får
  gamla sidor 400.
- Är metoden borta, eller används den inte längre av sidan, får gamla sidor 404. Metoden har då inte körts, så det går bra att
  be användaren ladda om sidan när `StatusCode` är `NotFound`.
- Bara det som den nya sidan läser i ett svar skickas. Slutar den läsa en egenskap får gamla sidor inget värde där.

## Fel i webbläsaren

Fel i sidornas JavaScript händer hos användarna, så servern vet inget om dem. Med en rad i `Program.cs` hamnar de i appens logg:

```csharp
app.MapBrowserErrors();
```

```
fail: Pageside.BrowserErrors[0]
      InvalidOperationException: Ordern finns inte.
         at Save (https://example.com/pageside/Orders.Index-da03779ccd.js:46:17)
         on /orders in Mozilla/5.0 …
```

Sidorna får då ett litet skript som skickar det som ingen kod har fångat, i React, SolidJS och csjsx. Även JavaScript och CSS som
inte går att ladda kommer med. Utan raden får sidorna inget skript, och servern tar inte emot något.

- Felmeddelandet, platsen i koden, sidans adress utan det som står efter `?` och webbläsarens namn skickas till den egna appen
  och ingen annanstans. Ett felmeddelande kan innehålla uppgifter om användaren.
- Fel från webbläsartillägg och andras skript räknas inte med.
- Den som når appen kan skicka påhittade fel. En server skriver därför högst 100 i minuten, och en sida skickar högst 10.
- Anropa `reportError(error)` för ett fel som du har fångat men ändå vill ha i loggen, till exempel i en error boundary i React.
- `Pageside.BrowserErrors` är kategorin i loggen. Använd den för att filtrera.

## Tester

```sh
npm run typecheck
dotnet test
```

Testerna använder exempelapparnas klientbyggen, så kör `npm run build` först. Webbläsartesterna laddar ner Chromium första
gången. Sätt `CHROMIUM_PATH` om du vill använda en Chromium som redan är installerad, eller `BROWSER` till `firefox` eller
`webkit` för att köra dem i en annan webbläsare. WebKit är det som Safari bygger på.

GitHub kör samma sak på varje PR och på `main`, se `.github/workflows/tests.yml`. Där körs webbläsartesterna i alla tre, och en
gång med färdiga paket i stället för koden i `src`. Den kontrollerar även att `models.ts` och `headless.d.ts` är incheckade som
de ska.

Fokus och Tab fungerar som i Safari bara på en Mac, och GitHub har ofta ingen ledig. Där körs testerna därför bara när du
startar dem själv, med *Run workflow* under *Actions* > *Tests*.

## Publicera paketen

Alla paket har samma version. Starta *Actions* > *Publish* > *Run workflow* på `main` och skriv den. Flödet bygger paketen, kör
webbläsartesterna mot dem, publicerar på NuGet och npm och skapar en release på GitHub.

Prova detsamma hos dig utan att något publiceras:

```sh
npm run pack -- 0.1.0
npm run test:packages
```

Paketen hamnar i mappen `artifacts`.

NuGet och npm litar på flödet, så det finns inga nycklar att spara. Det ställs in en gång:

1. **NuGet:** lägg till en policy under *Trusted Publishing*, med organisationen som ägare till paketen, repot
   `pageside/pageside`, filen `publish.yml` och miljön `release`.
2. **npm:** ett paket måste finnas innan npm kan lita på flödet. Publicera därför den första versionen själv: `npm login` och sedan
   `npm publish` för varje `.tgz`-fil i `artifacts`, med `core` först. Kör det här för `core`, `headless`, `react` och `solid`
   samma dag som nästa version ska ut, för npm glömmer det om det inte används inom två dagar:

   ```sh
   npx npm@latest trust github @pageside/core --repo pageside/pageside --file publish.yml --env release --allow-publish
   ```

## Så hänger det ihop

- `src/Pageside.AspNetCore` innehåller `AddPageside`, `UsePageside`, `MapPage` och `MapServerCalls`. Det har inga beroenden
  utanför .NET.
- `src/Pageside.V8` renderar React och SolidJS på servern i en pool av V8-instanser. Lägg till det med `AddPagesideV8()`.
  csjsx behöver det inte.
- `src/react` och `src/solid` är npm-paketen `@pageside/react` och `@pageside/solid`. En app väljer ett av dem,
  eller csjsx.
- `src/Pageside.Csjsx` och `src/Pageside.Csjsx.Generator` är tillsammans csjsx. Koden för webbläsaren ligger i mappen `client`.
- `src/csjsx` är tillägget till VS Code. Svaren i `.csjsx`-filer kommer från `src/Pageside.Csjsx.Editor`.
- `src/headless` är npm-paketet `@pageside/headless`, och `src/Pageside.Csjsx.Headless` är detsamma för csjsx.
- `src/core` är det som npm-paketen har gemensamt: Vite-tillägget och det lilla som V8 saknar.

### React och SolidJS

Vite bygger sidorna två gånger: uppdelade i filer för webbläsaren (`dist/client`) och som en enda fil för servern
(`dist/server.js`).

Med `npm run dev` byggs inget. Då ber .NET Vite att rendera varje sida, och hittar Vite genom filen `dist/dev-server`.
Det gäller bara i miljön Development.

Där skrivs även `Pages/models.ts`, när appen startar och när `dotnet watch` ändrar den. Typerna följer appens egna
JSON-inställningar, så en enum blir till exempel `'new' | 'shipped'`. Checka in filen, så går det att bygga utan att först
starta appen. Det som bara en egen `JsonConverter` vet blir `unknown`.

### csjsx

csjsx behöver varken Node eller npm, och lägger inte till några NuGet-paket i appen. Allt sker i `dotnet build`, i en
generator:

1. `JsxLowering.cs` gör om JSX i `.csjsx`-filerna till vanlig C#. Den kör servern som den är.
2. `Translator.cs` översätter sidans `Page`-metod, och det som den använder i projektet, till JavaScript. Den går efter vad
   C#-kompilatorn har förstått av koden, så typer och överlagringar blir rätt.
3. JavaScript och CSS blir strängar i appen, som `UsePageside` skickar till webbläsaren.

I webbläsaren finns fyra små bibliotek i mappen `client`: `csjsx.js` uppdaterar sidan, `dotnet.js` gör det som .NET gör
med till exempel `decimal`, datum och LINQ, `http.js` anropar servern och `form.js` sköter formulär. En sida får bara dem som
den behöver. `csjsx.js` tar över den HTML som `Server.cs` skriver, så de två måste ändras tillsammans. Det gäller även
`form.js` och `Forms.cs`.

En sida är en klass med samma namn som filen och en metod som heter `Page`. Viewmodellen behöver inga attribut utöver
`[Page]`. Bara de egenskaper som sidan läser skickas till webbläsaren.

Det här fungerar i en sida:

- `int`, `long`, `double`, `decimal`, datum, enum, text, tupler, listor, `Dictionary` och `HashSet`
- det mesta av LINQ, strängar och `Math`, mönstermatchning, lambdor och lokala funktioner
- egna klasser och records som inte ärver från någon annan
- `ToString` och interpolering med format som `N2`, `C`, `P1` och `d MMMM yyyy`
- `async` och `await` i händelser och i `Effect`, med `Task.Delay`, `Task.WhenAll` och `CancellationToken`
- [egna klasser på servern, formulär och `HttpClient`](#anropa-servern-från-csjsx)
- `try` med olika `catch` för olika undantag, även med `when`

Text blir likadan i webbläsaren som på servern, med serverns `CurrentCulture`. Välj språk med `UseRequestLocalization`.

Annat stoppar bygget med ett fel på raden där det står, till exempel `DateTime.Now`, `Regex` och arv. Behöver du något som
bara finns i JavaScript märker du en statisk metod med `[JavaScript("navigator.language")]`. Servern kör då metodens C#, som
ska ge samma svar. Metoden kan returnera en `Task`, och då väntar sidan på den.

Ett bibliotek kan ha en egen JavaScript-fil, som `[JavaScript]` då kan använda. Märk biblioteket med
`[assembly: JavaScriptModule("namn")]` och bädda in filen som `namn.js`.

Klick som görs och formulär som skickas innan sidan är redo sparas av ett litet skript i sidans `<head>` och körs sedan. Om en
Content Security Policy stoppar skript i sidan går de förlorade, men sidan fungerar.

Komponenter från npm fungerar inte i csjsx. Använd React eller SolidJS för sidor som behöver dem.

Färgerna i editorn finns i `src/csjsx/csjsx.tmLanguage.json`. De lägger till markup i de färgregler för C# som editorn redan har.
Vad som är markup bestäms även i `JsxLowering.cs`, så ändra de två tillsammans. Ett test jämför dem.

Förslag, fel och namn i editorn kommer från Roslyn. C#-tillägget har redan startat en server med projektet i, och tillägget i
`src/csjsx` ber den att ladda `Pageside.Csjsx.Editor`. Där görs `.csjsx`-filerna om till C# med samma `JsxLowering.cs` som i
bygget. Den håller reda på varifrån varje tecken kommer, så att en fråga om en plats i filen blir en fråga om samma plats i
C#-koden. Elementen i HTML kommer från VS Codes eget stöd för HTML.

För `.cs`-filer svarar servern som vanligt, men den ser bara C#-koden som `.csjsx`-filerna blir. Tillägget byter ut de platserna
mot dem i `.csjsx`-filerna, och tar över namnbytet när namnet finns där.

Vägen in i servern är öppen för andra tillägg men märkt som experimentell, så Microsoft kan ändra den. Ett test startar samma
server och frågar den på samma sätt. NuGet laddar ner den, cirka 65 MB, första gången du bygger testerna.

Klasser som bara gäller ibland skriver du som `class:active={villkor}`.

### Headless

Allt som komponenterna gör står i en enda fil, `src/headless/src/headless.js`. React och SolidJS har var sitt tunt lager
ovanpå, och csjsx skickar samma fil till webbläsaren. I C# finns bara de attribut som servern skriver. Ett test jämför HTML:en
från alla tre, så ändra `headless.js` och `Components.cs` tillsammans. `headless.d.ts` skapas av
`npm run typecheck -w src/headless`.

Så mycket som möjligt överlåts åt webbläsaren. Det som öppnas är en `popover` eller en `<dialog>`, så det hamnar överst, stängs med
Escape och ger tillbaka fokus utan att biblioteket behöver portaler eller fokusfällor. Webbläsare som saknar `position-area`
får läget uträknat i JavaScript.

## Bra att veta

- `@pageside/solid` använder SolidJS 1.9. Vite-tillägget för SolidJS 2 är fortfarande en förhandsversion.
- `RenderTimeout` stoppar en sida som fastnar i V8, men inte en csjsx-sida.
- V8 är inte Node. `fetch`, timers, `URL` och filsystem saknas när en sida renderas på servern. Hämta data i C#.
  Med `npm run dev` renderas sidan i Node, där de finns, så prova även bygget innan du är klar.
- Variabler utanför komponenterna lever kvar mellan förfrågningar och delas av alla besökare. Lägg aldrig användardata där.
- I React och SolidJS skickas hela viewmodellen till webbläsaren, även fält som sidan inte visar.
- I React och SolidJS blir `decimal` och `long` till `number`, som kan tappa precision.
