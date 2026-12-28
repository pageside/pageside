# Pageside

Pages for ASP.NET Core, written with components. An endpoint returns a view model, and it becomes a page. The browser gets HTML and
CSS, and JavaScript only for the parts that you mark.

> **Experimental.** All versions are previews, and things can change from one to the next.

This package is the base, and has no pages by itself. Add the one for what you want to write pages in, and this comes with it:

- [Pageside.CSharp](https://www.nuget.org/packages/Pageside.CSharp) for C# with JSX
- [Pageside.JavaScript](https://www.nuget.org/packages/Pageside.JavaScript) for React and SolidJS

An app can have both. Menus, dialogs and other components for them are in
[Pageside.Headless](https://www.nuget.org/packages/Pageside.Headless).

Start with [Your first page](https://github.com/pageside/pageside/blob/main/docs/first-page.md), or read about [the packages](https://github.com/pageside/pageside/blob/main/docs/packages.md).
