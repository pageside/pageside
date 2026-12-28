# The packages

You add the package for what you want to write pages in. The others come with it.

| What you want | Add |
| --- | --- |
| Pages in C# | `Pageside.CSharp` |
| Pages in React or SolidJS | `Pageside.JavaScript` |
| To add packages from npm with a command | `Pageside.Tool` |

Menus, dialogs and other [components](components.md) are in both, and a page only gets the JavaScript for them if it uses one.

A published app with pages in React or SolidJS takes about 250 MB, since it has V8 in it. With pages only in C#, Pageside adds less
than 1 MB. An app can have [both](pages.md#c-and-react-in-the-same-app).

This is all of the packages:

| Package | What it is |
| --- | --- |
| `Pageside` | The base: `MapPage`, `[Page]`, `AddPageside` and `UsePageside`. The others bring it with them, and it shows nothing by itself. |
| `Pageside.CSharp` | Pages in C# with JSX. |
| `Pageside.JavaScript` | Pages in React and SolidJS. It has V8, which renders them on the server. |
| `Pageside.Build` | Builds the pages in React and SolidJS. It comes with `Pageside.JavaScript`. |
| `Pageside.Tool` | The command `dotnet pageside`, which adds and removes packages from npm. |

## Previews

Pageside is experimental, so all versions are previews, such as `0.2.0-preview.1`. Add `--prerelease`, or NuGet says that there is no
stable version:

```sh
dotnet add package Pageside.CSharp --prerelease
```

In Visual Studio, check *Include prerelease*.

Names and behavior can change between two previews, and the [releases](https://github.com/pageside/pageside/releases) say what has
changed. Use the same version of all the packages.

## From 0.2.0-preview.1

`Pageside.CSharp.Headless` is now a part of `Pageside.CSharp`. Remove the package from the app. The code is the same, but if you have
written the name of a type, such as `Menu` or `Dialog`, it is now in the namespace `Pageside.CSharp.Components`.

## From 0.1.0

Two things have changed since 0.1.0: what the packages are called, and what the browser gets.

### New names

| In 0.1.0 | Now |
| --- | --- |
| `Pageside.AspNetCore` | `Pageside` |
| `Pageside.V8`, with `AddPagesideV8()` | `Pageside.JavaScript`, with `AddPagesideJavaScript()` |
| `Pageside.Csjsx` and `Pageside.Csjsx.Headless` | `Pageside.CSharp` |

The namespace `Pageside.Csjsx` is now `Pageside.CSharp`.

### Pages have no JavaScript unless you say so

In 0.1.0 the browser took over every page. Now a page is only HTML, until you [mark what should run in the browser](rendering.md).

To get what you had, mark the page itself: `[Client]` on the method `Page` in C#, or `'use client'` at the top of the file in React and
SolidJS. The build stops and tells you where, if a page needs it. Then you can move the mark to a smaller part when you want to.
