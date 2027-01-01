using Pageside.Build;

namespace Pageside.Tests;

/// <summary>Builds small apps that have a postcss.config.mjs.</summary>
public sealed class PostCssTests : AppWithPostCss
{
    [Fact]
    public async Task Plugins_can_be_written_in_all_ways_that_PostCSS_has()
    {
        Write("Styles/plugin.cjs", """
            const { join } = require('node:path')
            module.exports = (options = {}) => ({
              postcssPlugin: 'own',
              Declaration(node) {
                if (node.value === 'file') node.value = require('fs').readFileSync(join(__dirname, 'color.css'), 'utf8') + (options.end ?? '')
              },
            })
            module.exports.postcss = true
            """);
        Write("Styles/color.css", "#12345");
        Write("Pages/Index.css", "p { color: file }");
        const string page = "import './Index.css'\nexport default () => <p />";

        await Check("mjs", "import own from './Styles/plugin.cjs'\nexport default { plugins: [own({ end: '6' }), false] }", "#123456");
        await Check("cjs", "module.exports = { plugins: [[require('./Styles/plugin.cjs'), { end: '7' }]] }", "#123457");
        await Check("ts", "import own from './Styles/plugin.cjs'\nconst end: string = '8'\nexport default () => ({ plugins: [own({ end })] })", "#123458");
        await Check("js", "module.exports = context => ({ plugins: { '@tailwindcss/postcss': false, ['./Styles/plugin.cjs']: { end: context.env === 'production' ? '9' : '' } } })", "#123459");

        async Task Check(string kind, string config, string color)
        {
            Write($"postcss.config.{kind}", config);
            Assert.Contains($"color:{color}", (await BuildAsync(page)).Css);
            File.Delete(Path.Combine(App, $"postcss.config.{kind}"));
        }
    }

    /// <summary>The answers are what Node gives.</summary>
    [Fact]
    public async Task Plugins_have_the_parts_of_Node_that_they_mostly_need()
    {
        Write("Pages/Index.css", "p { color: red }");
        Write("Styles/load.cjs", "module.exports = async name => require(`./${name}.cjs`)");
        Write("Styles/color.cjs", "module.exports = 'blue'");
        Write("postcss.config.mjs", """
            import path from 'node:path'
            import fs, { existsSync } from 'fs'
            import { readFile } from 'fs/promises'
            import { fileURLToPath, parse, pathToFileURL } from 'url'
            import { createHash } from 'crypto'
            import { createRequire } from 'module'
            import { promisify, inherits } from 'util'
            import EventEmitter from 'events'
            const heard = []
            function Old() { EventEmitter.call(this) }
            inherits(Old, EventEmitter)
            new Old().once('a', x => heard.push(x)).emit('a', 1)
            const answers = async () => [
              path.join('/a/b', '../c', './d.x.css'), path.normalize('a//b/../../../c/'), path.resolve('/a', 'b', '..', 'c/'), path.relative('/a/b/c', '/a/d'),
              path.dirname('/a'), path.dirname('a/b/'), path.dirname('a'), path.basename('/a/b.css', '.css'), path.extname('/a.b/.c'), path.extname('a.b.css'),
              path.relative(process.cwd(), import.meta.filename), existsSync('missing'), fs.statSync('Pages').isDirectory(), fs.readdirSync('Pages').join('+'),
              (await readFile(new URL('./Pages/Index.css', import.meta.url))).toString().slice(0, 3), (await promisify(fs.readFile)('Pages/Index.css', 'utf8')).length,
              fileURLToPath(pathToFileURL('/a b/å.css')), createHash('sha256').update('å').digest('hex').slice(0, 8), Buffer.from('å€').toString('base64'),
              Buffer.from('w6U=', 'base64').toString(), atob('YQ=='), createRequire(import.meta.url)('./package.json').private, heard.join(),
              await new Promise(done => setTimeout(done, 5, 'later')), new TextDecoder().decode(new TextEncoder().encode('é')), process.env.NODE_ENV,
              await require('./Styles/' + 'load.cjs')("color"), parse('./a.png?b#c').pathname, Buffer.isEncoding('UTF-8'),
            ]
            export default { plugins: [{ postcssPlugin: 'answers', async Once(root) { root.append({ selector: 'i', nodes: [] }); root.last.append({ prop: '--answers', value: (await answers()).join('|') }) } }] }
            """);

        var (css, _) = await BuildAsync("import './Index.css'\nexport default () => <p />");

        Assert.Contains(
            "--answers:/a/c/d.x.css|../c/|/a/c|../../d|/|a|.|b||.css|postcss.config.mjs|false|true|Index.css+Index.tsx|p {|16|/a b/å.css|e83979df|w6Xigqw="
            + "|å|a|true|1|later|é|production|blue|./a.png|true", css);
    }

    /// <summary>What they read can end up in the CSS. A file with other settings, the app gives them itself.</summary>
    [Fact]
    public async Task Plugins_can_only_read_some_of_the_files()
    {
        Write("Pages/Index.css", "p { color: brand }");
        Write("colors.json", """{ "brand": "#123456" }""");
        Write("Pages/icon.svg", "<svg/>");
        const string page = "import './Index.css'\nexport default () => <p />";

        Write("postcss.config.mjs", """
            import { existsSync, readFileSync } from 'fs'
            import colors from './colors.json'
            const read = ['package.json', 'Pages/icon.svg'].map(file => readFileSync(file).length > 0)
            let code
            try { readFileSync('colors.json') } catch (error) { code = error.code }
            const size = `${existsSync('colors.json')}-${read}-${code}`
            export default { plugins: [{ postcssPlugin: 'own', Declaration(node) { node.value = colors[node.value] ?? node.value }, Once(root) { root.first.append({ prop: '--read', value: size }) } }] }
            """);
        Assert.Contains("p{color:#123456;--read:true-true,true-EACCES}", (await BuildAsync(page)).Css);

        Write("postcss.config.mjs", "import { readFileSync } from 'fs'\nexport default { plugins: [{ postcssPlugin: 'own', Once() { readFileSync('colors.json', 'utf8') } }] }");
        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync(page));
        Assert.StartsWith("Pages/Index.css : error : 'colors.json' can't be read by PostCSS and its plugins.", e.ForMSBuild);

        // A plugin can say that something is wrong in any file.
        Write("postcss.config.mjs", "export default { plugins: [{ postcssPlugin: 'own', Once() { throw { reason: 'Wrong', file: process.cwd() + '/colors.json', line: 1, column: 3 } } }] }");
        e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync(page));
        Assert.Equal("colors.json(1,3): error : Wrong", e.ForMSBuild);
        Assert.DoesNotContain("#123456", e.Message);
    }

    /// <summary>Otherwise it could be a package that wants everybody to have them.</summary>
    [Fact]
    public async Task Files_are_copied_when_the_app_has_their_addresses()
    {
        Write("Pages/Index.css", "p { background: logo }");
        Write("Images/logo.png", "");
        Write("files.json", """{ "logo": "../Images/logo.png" }""");
        const string page = "import './Index.css'\nexport default () => <p />";

        Write("postcss.config.mjs", "import files from './files.json'\nexport default { plugins: [{ postcssPlugin: 'own', Declaration(node) { if (files[node.value]) node.value = `url(${files[node.value]})` } }] }");
        Assert.Single((await BuildAsync(page)).Build.Files.Keys, f => f.StartsWith("logo-"));

        Write("postcss.config.mjs", "export default { plugins: [{ postcssPlugin: 'own', Declaration(node) { if (node.value === 'logo') node.value = `url(${['..', 'Images', 'logo'].join('/')}.png)` } }] }");
        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync(page));
        Assert.StartsWith("Pages/Index.css : error : 'Images/logo.png' isn't copied for the browser", e.ForMSBuild);

        // The code of the pages can ask for them too.
        Assert.Single((await BuildAsync($"import logo from '../Images/logo.png'\n{page.Replace("<p />", "<img src={logo} />")}")).Build.Files.Keys, f => f.StartsWith("logo-"));
    }

    [Theory]
    [InlineData("a { b: url(../Images/a.svg) }", "Images/a.svg", true)]
    [InlineData("a { b: URL( \"../Images/a (1).svg?b#c\" ) }", "Images/a (1).svg", true)]
    [InlineData(@"a { b: url(../Images/a\ b.svg) }", "Images/a b.svg", true)]
    [InlineData("\"it's\" './a.svg' \"\"", "Pages/a.svg", true)]
    [InlineData("`url(../Images/${name}.svg)`", "Images/a.svg", true)]
    [InlineData("`url(../Images/${name}.svg)`", "Images/Private/a.svg", false)]
    [InlineData("`url(../Images/${name}.svg)`", "Images/a.png", false)]
    [InlineData("`url(../Images/${name})`", "Images/a.svg", false)]
    [InlineData("a { b: url(@/icons/a.svg) }", "Images/icons/a.svg", true)]
    [InlineData("a { b: url(@/icons/a.svg) }", "Private/a.svg", false)]
    [InlineData("'/icons/a.svg', 'icons/a.svg'", "Images/icons/a.svg", false)]
    [InlineData("a { b: url(../Images/a.svg) }", "Private/a.svg", false)]
    [InlineData("a { b: url(a.svg) }", "Images/aa.svg", false)]
    public void Knows_which_files_an_address_can_lead_to(string text, string file, bool leads) =>
        Assert.Equal(leads, Address.In(text, Path.Combine(App, "Pages")).Any(a => a.LeadsTo(Path.GetFullPath(file, App))));

    [Theory]
    [InlineData("export default { plugins: { 'missing': {} } }", "postcss.config.mjs(1,30): error : 'missing' can't be found. Is the package installed?")]
    [InlineData("export default { plugins: [", "postcss.config.mjs(1,28): error : ")]
    [InlineData("import missing from 'missing'\nexport default {}", "postcss.config.mjs(1,21): error : 'missing' can't be found.")]
    [InlineData("export default { plugins: [missing] }", "postcss.config.mjs : error : ReferenceError: missing is not defined")]
    [InlineData("export default { plugins: [{ postcssPlugin: 'own', Once: root => root.missing() }] }", "Pages/Index.css : error : TypeError: undefined is not a function (in own)")]
    [InlineData("import { exec } from 'child_process'\nexport default () => exec('ls')", "postcss.config.mjs : error : exec in child_process is something in Node that Pageside doesn't have.")]
    public async Task Says_what_is_wrong_in_the_settings(string config, string error)
    {
        Write("postcss.config.mjs", config);
        Write("Pages/Index.css", "p { color: red }");

        var e = await Assert.ThrowsAsync<ClientBuildException>(() => BuildAsync("import './Index.css'\nexport default () => <p />"));

        Assert.StartsWith(error, e.ForMSBuild);
    }
}
