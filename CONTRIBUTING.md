# Contributing

You need the .NET 10 SDK. [How it works](docs/how-it-works.md) tells what is where.

Try a change in one of the sample apps:

```sh
dotnet watch --project samples/Orders.CSharp
```

The versions of the NuGet packages that the projects use are in `Directory.Packages.props`.

## Tests

```sh
dotnet run --project src/Pageside.Build -- types src/packages tsconfig.types.json tsconfig.libraries.json tsconfig.json
dotnet test
```

The first command checks the types in `src/packages`. The browser tests download Chromium the first time. Set `CHROMIUM_PATH` if you
want to use a Chromium that is already installed, or `BROWSER` to `firefox` or `webkit` to run them in another browser. WebKit is
what Safari is built on.

GitHub runs the same on every PR and on `main`, see `.github/workflows/tests.yml`. There, the browser tests run in all three, and
with finished packages instead of the code in `src` on both Linux and Windows. It also checks that `models.ts` and `headless.d.ts`
are checked in as they should be.

It takes a Mac for the focus and Tab to work as in Safari, and GitHub often has none free. So the tests only run on one when you
start them yourself, with *Run workflow* under *Actions* > *Tests*.

## Documentation

The documentation is in `README.md` and `docs`, and each package has a short `README.md` of its own that is shown on NuGet. Change
them together with the code.

The picture in `docs/how-it-works.md` is a drawing that can be changed. Open `docs/how-it-works.drawio.svg` in VS Code with the
extension [Draw.io Integration](https://marketplace.visualstudio.com/items?itemName=hediet.vscode-drawio), or in
[draw.io](https://app.diagrams.net).

## Publishing the packages

All packages have the same version, such as `0.3.0`. A preview ends with `-preview.` and a number, such as `0.3.0-preview.1`. NuGet
then marks the packages as prerelease, and only installs them with `--prerelease`.

Start *Actions* > *Publish* > *Run workflow* on `main` and enter the version. For a stable version, also check the box that says so. The
workflow builds the packages, runs the browser tests with them, publishes on NuGet, and creates a release on GitHub. It stops at once
if the version doesn't look like one of those above, or if NuGet already has it.

A stable version can't use previews of other packages. So `Pageside.Compiler` and `Pageside.Engine` have to be stable first, in
`Directory.Packages.props`.

The packages are always built with the SDK in `.github/global.json`. Dependabot opens a PR when there is a newer one, and when there
are newer versions of the actions that the workflows use. The version is only locked on GitHub, so any SDK for .NET 10 works on your
own computer.

Try the same on your own computer, without publishing anything:

```sh
dotnet pack --output artifacts -p:Version=0.3.0-preview.1
dotnet run scripts/test-packages.cs
```

The packages end up in the folder `artifacts`.

NuGet trusts the workflow, so there are no keys to keep. This is set up once: add a policy under *Trusted Publishing* for the
packages `Pageside*`, with the organization as their owner, the repository `pageside/pageside`, the file `publish.yml` and the
environment `release`.
