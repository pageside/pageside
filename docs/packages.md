# The packages

Add the package for what you want to write pages in, and `Pageside.Headless` if you want the components. The others come with them.

| What you want | Add |
| --- | --- |
| Pages in C# | `Pageside.CSharp` |
| Pages in React | `Pageside.JavaScript` |
| Menus, dialogs and other [components](components.md), in both | `Pageside.Headless` |
| To add packages from npm with a command | `Pageside.Tool` |

Pageside adds about 6 MB to a published app with pages in React, and less than 1 MB when they are only in C#. An app can have
[both](pages.md#c-and-react-in-the-same-app).

This is all of the packages:

| Package | What it is |
| --- | --- |
| `Pageside` | The base: `MapPage`, `[Page]`, `AddPageside` and `UsePageside`. `Pageside.CSharp` and `Pageside.JavaScript` bring it with them, and it shows nothing by itself. |
| `Pageside.CSharp` | Pages in C# with JSX. |
| `Pageside.JavaScript` | Pages in React. It has the engine that renders them on the server. |
| `Pageside.Headless` | Components without a look of their own, for pages in C# and React. An app only gets the part for what it has pages in. |
| `Pageside.Build` | Builds the pages in React. It comes with `Pageside.JavaScript`. |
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

## From 0.2.0-preview.2

Pageside no longer has pages in SolidJS. An app with them can stay on 0.2.0-preview.2, which has
[its own documentation](https://github.com/pageside/pageside/blob/v0.2.0-preview.2/docs/react-and-solidjs.md), or move its pages to
React or C#.

## From 0.2.0-preview.1

The components are now in `Pageside.Headless`, for all kinds of pages.

- **C#:** replace the package `Pageside.CSharp.Headless` with `Pageside.Headless`. The code is the same.
- **React:** add `Pageside.Headless` if you import from `@pageside/headless`. The build says so if it is missing.

## From 0.1.0

Two things have changed since 0.1.0: what the packages are called, and what the browser gets.

### New names

| In 0.1.0 | Now |
| --- | --- |
| `Pageside.AspNetCore` | `Pageside` |
| `Pageside.V8`, with `AddPagesideV8()` | `Pageside.JavaScript`, with `AddPagesideJavaScript()` |
| `Pageside.Csjsx` | `Pageside.CSharp` |
| `Pageside.Csjsx.Headless`, or `@pageside/headless` in React | `Pageside.Headless` |

The namespace `Pageside.Csjsx` is now `Pageside.CSharp`.

### Pages have no JavaScript unless you say so

In 0.1.0 the browser took over every page. Now a page is only HTML, until you [mark what should run in the browser](rendering.md).

To get what you had, mark the page itself: `[Client]` on the method `Page` in C#, or `'use client'` at the top of the file in React.
The build stops and tells you where, if a page needs it. Then you can move the mark to a smaller part when you want to.
