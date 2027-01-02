# How it works

This is for those who want to change Pageside, or are curious. You don't need it to use Pageside.

![Pages in C# become C# for the server and JavaScript for the browser in dotnet build. Pages in React are built by Pageside.Compiler. When somebody opens a page, the server makes HTML of it, and the browser gets JavaScript for what is marked.](how-it-works.drawio.svg)

The numbers are the steps in [From an endpoint to a page](#from-an-endpoint-to-a-page).

## The parts

- `src/Pageside` has `AddPageside`, `UsePageside`, `MapPage` and `MapServerCalls`. It depends on nothing outside .NET.
- `src/Pageside.JavaScript` renders React on the server in a pool of JavaScript engines. Pages in C# don't need it.
- `src/Pageside.Build` installs npm packages and builds the pages. `Pageside.JavaScript` uses it during development, and `dotnet publish`
  runs it.
- `src/packages/client` has the JavaScript that is Pageside's own in React and Preact. `Pageside.Build` has a copy, and puts it in the
  app as `node_modules/@pageside/client`. It also has what the engine lacks: `web` has functions such as `URL`, and `node` has small
  versions of the parts of Node that packages import. `WebFunctions.cs` and `NodeParts.cs` in `Pageside.Build` belong to them.
- `src/Pageside.Tool` is the command `dotnet pageside`. It has the part of `Pageside.Build` that installs packages.
- `src/Pageside.CSharp` and `src/Pageside.CSharp.Generator` together are csjsx. The code for the browser is in the folder `client`.
- `src/csjsx` is the extension to VS Code. The answers in `.csjsx` files come from `src/Pageside.CSharp.Editor`.
- `src/packages/headless` has the components for React, and `src/Pageside.Headless` is the same for csjsx. Both are in the package
  `Pageside.Headless`.

"csjsx" is what the pages in C# with JSX are called in the code, after their file extension.

## From an endpoint to a page

1. The endpoint returns a view model. `PageResult.cs` looks for a page in C# for it, and otherwise asks `Pageside.JavaScript`.
2. The page is rendered to HTML, on the server.
3. `PageResult.cs` adds tags for the CSS, and for the JavaScript if something in the page needs it.
4. The browser shows the HTML. If there is JavaScript, it takes over the elements that are already there.

### Islands

A page is static unless it is marked. While a static page is rendered, a marked component leaves more than its HTML: marks around it, and
what it was given. The first tells the browser where the island is, and the second what to start it with.

| | The marks | What it was given |
| --- | --- | --- |
| C# | the comments `<!--island 0-->` and `<!--/island-->` | JSON in a `<script>` last in the page |
| React | the element `<pageside-island>`, which has no box of its own | JSON in an attribute on the element |

- The renderer also tells which islands the page has this time, so only their scripts are loaded. One that a condition left out isn't.
- Each island is taken over by itself. Ids that the library gives out start with something of their own in each, so that they are
  the same on the server as in the browser and never the same in two islands.
- A marked component in an island, or on an interactive page, is an ordinary component.
- In C#, the generator adds a line first in a marked method for the server: if the page around it is static, it is an island. That is
  in `Components.cs`. `Server.cs` writes the marks, and `client/csjsx.js` finds them.
- In React, `ClientBuilder.cs` puts a function around what a marked file exports, in the build for the server. It is in
  `src/packages/client`, with a folder each for React and Preact.

## React

The pages are built twice: as a single file for the server, and split into files for the browser. The second build only has the files
that start with `'use client'`, and what they import. With `preact` under `dependencies` in `package.json`, everything that imports
React gets Preact.

1. `Npm/PackageInstaller.cs` puts the packages in `node_modules`. It chooses versions by the same rules as npm. `Npm/Audit.cs` looks
   for known vulnerabilities in them.
2. `ClientBuilder.cs` decides what goes in which file, and `Pageside.Compiler` builds them. It remembers the files that it has read, so
   only what has changed is read again when a page is saved. On the server, each page is loaded by itself, so one that can't be loaded
   there doesn't stop the others.
3. `PostCss/PostCss.cs` gives the app's CSS to PostCSS, if there is a `postcss.config.mjs`. PostCSS and the plugins are the app's own
   packages. `PostCss/NodeHost.cs` runs them in `Pageside.Engine`. They have the same parts of Node as the pages, and `tools/node.js` adds
   what only they need, such as files. Tailwind's own search for classes is a program for each kind of computer, so
   `PostCss/ClassNames.cs` looks for them instead.
4. `TypeCheck.cs` runs TypeScript. It is the only program that isn't .NET, and the pages are shown without waiting for it. It also runs on
   a file that `PageModels.cs` writes in `node_modules/.pageside`, which gives each page its view model as the server does.

`DeadCode.cs` finds what would do nothing in the files that only the server has.

[`Pageside.Compiler` and `Pageside.Engine`](https://github.com/pageside/compiler) are packages of their own. The engine makes .NET
code of the script for the server. `dotnet publish` saves that code beside the script, so that the app doesn't have to make it. With
`PublishReadyToRun`, the .NET SDK makes machine code of it as well, as it does with the app's own code.

In the Development environment the app does this when it starts, and keeps the build in memory. `ClientBuilds.cs` looks for changes in
the files, and tells the pages that are open. `dotnet publish` does the same with `Pageside.Build.targets`, and puts the result in the
folder `pageside` of the published app. Nothing is fetched or built in production.

A published app creates an engine when it starts, and loads the pages in it a second later, one at a time. The first visitors would have
to wait for that otherwise. The second in between is for apps that are started by their first visitor, who needs the processor more. This
is in `PageRenderer.cs`. The other engines are created when several pages are rendered at the same time.

During development, React or Preact is in a script of its own for the server, and all other npm packages are in one more. Then .NET code
only has to be made of the app's own files when one of them is saved. The packages are built again when the pages use something new from
them. The code for the library and the packages, and for PostCSS and its plugins, is kept in `node_modules/.pageside`. The browser has the
packages in a file of their own too. An open page keeps it when a file is saved, so there is only one copy of the library. The scripts
that have changed get names that no script has had, since a page only runs a script once for each name. Otherwise nothing would happen
when a file is changed back to what it was before.

The versions of TypeScript, and of what keeps the state of a page when it is saved, are in `src/Pageside.Build/tools/package.json`. The
lock file beside it must have the packages for all kinds of computers, and has them when Pageside makes it: remove it and run
`dotnet run --project src/Pageside.Build -- types src/Pageside.Build/tools`.

## C#

Pages in C# need nothing from npm, and add no NuGet packages from others to the app. Everything happens in `dotnet build`, in a
generator:

1. `JsxLowering.cs` turns the JSX in the `.csjsx` files into ordinary C#. The server runs it as it is. `Nesting.cs` has the rules in HTML
   for which elements can be in each other.
2. `Translator.cs` translates what is marked with `[Client]`, and what it uses in the project, to JavaScript. It goes by what the C#
   compiler has understood of the code, so types and overloads are right.
3. `StaticCode.cs` goes through the rest of each page, to find what would do nothing there and which CSS belongs to the page.
   `LostSignals.cs` finds signals that are read where nothing runs again when they change.
4. The JavaScript and the CSS become strings in the app, which `UsePageside` sends to the browser.

In the browser there are four small libraries, from the folder `client`: `csjsx.js` updates the page, `dotnet.js` does what .NET
does with, for example, `decimal`, dates and LINQ, `http.js` calls the server and `form.js` takes care of forms. A page only gets the
ones it needs. `csjsx.js` takes over the HTML that `Server.cs` writes, so the two must be changed together. So must `form.js` and
`Forms.cs`, and the rules that `FieldRules.cs` sends with the page.

The libraries are minified when Pageside is built, by `MinifiedScript.targets`. `dotnet.js`, `http.js` and `headless.js` are also divided into
the functions that they have, with what each uses of the others. When the app starts, it puts together files with what its pages use, and
leaves out the rest. All pages get the same files, so that the browser only gets them once. That is in the two files called
`ScriptParts.cs`.

The code of a page isn't minified, so that an error in the app's log says which method it comes from. That would only make the JavaScript
a few percent smaller.

Clicks that are made and forms that are sent before the JavaScript is ready are kept by a small script in the page's `<head>`, and run
afterwards. If a Content Security Policy stops scripts in the page they are lost, but the page works.

The colors in the editor are in `src/csjsx/csjsx.tmLanguage.json`. They add markup to the color rules for C# that the editor already
has. `JsxLowering.cs` also decides what is markup, so change the two together. A test compares them.

Suggestions, errors and names in the editor come from Roslyn. The C# extension has already started a server with the project in it,
and the extension in `src/csjsx` asks it to load `Pageside.CSharp.Editor`. There, the `.csjsx` files are turned into C# with the same
`JsxLowering.cs` as in the build. It keeps track of where each character comes from, so that a question about a place in the file
becomes a question about the same place in the C# code. The elements in HTML come from VS Code's own support for HTML.

For `.cs` files the server answers as usual, but it only sees the C# code that the `.csjsx` files become. The extension replaces
those places with the ones in the `.csjsx` files, and takes over a rename when the name is there.

The way into the server is open to other extensions but marked as experimental, so Microsoft may change it. A test starts the same
server and asks it in the same way. NuGet downloads it, about 65 MB, the first time you build the tests.

## Components

Everything that the components do is in a single file, `src/packages/headless/headless.js`. React has a thin layer on top of it,
and csjsx sends the same file to the browser. The C# only has the attributes that the server writes. A test compares the HTML from
both, so change `headless.js` and `Components.cs` together. `headless.d.ts` is made by the
first command under [Tests](../CONTRIBUTING.md#tests).

An app only gets the part for what its pages are written in. `Pageside.Headless.targets` adds the C# if the app has `Pageside.CSharp`,
and puts the JavaScript in `node_modules/@pageside/headless` if it has a `package.json`. So the package doesn't depend on
`Pageside.CSharp`, which an app in React would get too.

As much as possible is left to the browser. What opens is a `popover` or a `<dialog>`, so it is on top, closes with Escape and gives
back the focus without any portals or focus traps in the library. For browsers without `position-area`, the position is calculated in
JavaScript.
