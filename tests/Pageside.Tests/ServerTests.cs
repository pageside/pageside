using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pageside.Build;

namespace Pageside.Tests;

/// <summary>
/// What packages from npm find when a page renders on the server. The answers are what Node gives. Nobody has installed these packages, and only
/// those that begin with @pageside are left alone then.
/// </summary>
public sealed class ServerTests() : SmallApp("react")
{
    [Fact]
    public async Task Packages_have_the_web_functions_that_they_mostly_need()
    {
        Write("node_modules/@pageside/answers/index.js", """
            module.exports = () => {
              const wrong = run => { try { return run() } catch (error) { return error.name } }
              const page = new URL('../b?x=1&y=å#z', 'https://User:pw@EXAMPLE.com:443/a/räksmörgås/c')
              page.searchParams.append('x', '2 3')
              const heard = []
              const target = new EventTarget()
              target.addEventListener('a', event => heard.push(event.type), { once: true })
              target.dispatchEvent(new Event('a'))
              target.dispatchEvent(new Event('a'))
              const abort = new AbortController()
              abort.signal.addEventListener('abort', () => heard.push(abort.signal.reason.name))
              abort.abort()
              const form = new FormData()
              form.append('a', '1')
              const response = new Response('{"a":[1]}', { headers: { 'X-A': 'b' } })
              return [
                page.href, new URL('http://räksmörgås.se').host, new URL('http://[::1]:80/').host, wrong(() => new URL('/a')), URL.canParse('a:b'),
                // It would take minutes if .NET got all of it.
                URL.canParse('http://a' + '\u0300\u0316'.repeat(5e5)),
                new URLSearchParams({ a: 'b c' }).toString(), new TextDecoder().decode(new TextEncoder().encode('å€😀')), new TextDecoder('utf-16le').decode(Uint8Array.of(228, 0)),
                btoa('\xe5'), atob('5Q=='), wrong(() => btoa('€')), structuredClone(new Map([['a', new Date(0)]])).get('a').getTime(), wrong(() => structuredClone(() => 1)),
                heard.join('+'), [...form].join(), new Headers({ 'X-A': 'b' }).get('x-a'), response.headers.get('x-a'), response.ok, response.status,
                new Request('http://a.se', { method: 'post' }).method, crypto.randomUUID().length, crypto.getRandomValues(new Uint8Array(4)).length, typeof setTimeout(() => {}, 5) !== 'undefined',
                typeof performance.now(), global === globalThis, self === globalThis, typeof window, typeof navigator.userAgent,
              ].join('|')
            }
            """);

        Assert.Equal(
            "https://User:pw@example.com/a/b?x=1&y=%C3%A5&x=2+3#z|xn--rksmrgs-5wao1o.se|[::1]|TypeError|true|false|a=b+c|å€😀|ä|5Q==|å|InvalidCharacterError|0|DataCloneError|a+AbortError|a,1|b|b|true|200|POST|36|4|true|number|true|true|undefined|string",
            await AnswersAsync());
    }

    [Fact]
    public async Task Packages_have_the_parts_of_Node_that_they_mostly_need()
    {
        Write("node_modules/@pageside/answers/index.js", """
            const { AsyncLocalStorage } = require('async_hooks')
            const assert = require('assert')
            const { Buffer: B } = require('buffer')
            const crypto = require('node:crypto')
            const EventEmitter = require('events')
            const http = require('http')
            const path = require('path')
            const { StringDecoder } = require('string_decoder')
            const { Readable, Transform } = require('stream')
            const url = require('url')
            const util = require('node:util')
            class Own extends Transform {}
            class Agent extends http.Agent {}
            function Old() { EventEmitter.call(this) }
            util.inherits(Old, EventEmitter)
            module.exports = () => {
              const heard = []
              const old = new Old()
              old.once('a', x => heard.push(x))
              old.prependListener('a', x => heard.push(-x))
              old.emit('a', 1)
              old.emit('a', 2)
              const wrong = run => { try { return run() } catch (error) { return error.name } }
              const storage = new AsyncLocalStorage()
              const decoder = new StringDecoder('utf8')
              return [
                heard.join('+'), old.listenerCount('a'), old.emit('b'), old instanceof EventEmitter, wrong(() => old.emit('error', new RangeError('x'))),
                util.format('%s is %d%% %j', 'a', 5, { b: 1 }, 'c'), util.isDeepStrictEqual({ a: [1] }, { a: [1] }), util.types.isDate(new Date()), typeof util.promisify(() => {}),
                path.join('a', '../b.x', 'c'), url.parse('http://a.se:80/b?c=1#d').pathname, url.resolve('/a/b', 'c'),
                B.from('å€').toString('hex'), B.from('_-8', 'base64').toString('base64'), B.concat([B.from('a'), B.alloc(1, 98)]).toString(), B.from('abc').slice(1).toString(), B.compare(B.from('a'), B.from('b')),
                B.from('hej', 'utf16le').length, B.isBuffer(B.from('')), JSON.stringify(B.from('a')), B.byteLength('å'),
                storage.run(1, () => storage.getStore()), storage.getStore() === undefined, crypto.randomBytes(4).length, decoder.write(B.from([0xc3])) + decoder.write(B.from([0xa5])),
                wrong(() => assert.deepStrictEqual({ a: 1 }, { a: 2 })), wrong(() => assert(true)), typeof Own, typeof Agent, typeof Readable, typeof process.env, process.cwd().length > 0,
              ].join('|')
            }
            """);

        Assert.Equal(
            """-1+1+-2|1|false|true|RangeError|a is 5% {"b":1} c|true|true|function|b.x/c|/b|/a/c|c3a5e282ac|/+8=|ab|bc|-1|6|true|{"type":"Buffer","data":[97]}|2|1|true|4|å|AssertionError||function|function|function|object|true""",
            await AnswersAsync());
    }

    [Fact]
    public async Task What_needs_Node_can_be_imported_but_not_used()
    {
        Write("node_modules/@pageside/answers/index.js", """
            const fs = require('fs')
            import('node:fs/promises')
            module.exports = () => { try { fs.readFileSync('x') } catch (error) { return error.message } }
            """);

        Assert.Equal("readFileSync in fs is something in Node that Pageside doesn't have.", await AnswersAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_page_that_can_not_be_loaded_does_not_stop_the_others(bool isDevelopment)
    {
        Write("node_modules/@pageside/map/index.js", "import { name } from './name.js'; window.map = name; export const Map = () => name");
        Write("node_modules/@pageside/map/name.js", "export const name = 'a map'");
        Write("Pages/parts/Map.tsx", "'use client'\nimport { Map } from '@pageside/map'\nimport { Title } from './Title.tsx'\nexport default () => <><Title /><Map /></>");
        Write("Pages/parts/Title.tsx", "export const Title = () => <h1>The title</h1>");
        Write("Pages/Direct.tsx", "'use client'\nimport Map from './parts/Map.tsx'\nexport default () => <Map />");
        Write("Pages/Other.tsx", "import { Title } from './parts/Title.tsx'\nexport default () => <Title />");
        Write("Pages/Lazy.tsx", """
            'use client'
            import { lazy, Suspense, useEffect, useState } from 'react'
            const Map = lazy(() => import('./parts/Map.tsx'))
            export default function Lazy() {
              const [isInBrowser, setIsInBrowser] = useState(false)
              useEffect(() => setIsInBrowser(true), [])
              return isInBrowser ? <Suspense><Map /></Suspense> : <p>Loading</p>
            }
            """);
        var build = await new ClientBuilder(App, isDevelopment).BuildAsync();
        using var renderer = new PageRenderer(Options.Create(new JavaScriptOptions { MaxRenderers = 1 }), NullLogger<PageRenderer>.Instance);
        if (!isDevelopment)
        {
            await renderer.WarmUpAsync(build.Server, build.Pages.Keys, TestContext.Current.CancellationToken);
        }

        for (var i = 0; i < 2; i++)
        {
            var error = await Assert.ThrowsAsync<PageRenderException>(() => RenderAsync(renderer, build, "Direct"));

            Assert.StartsWith("The page 'Direct' could not be rendered. ReferenceError: window is not defined, since something that the page imports", error.Message);
            Assert.Equal(2, error.Message.Split("Map.tsx'").Length);
            Assert.Contains("<h1>The title</h1>", await RenderAsync(renderer, build, "Other"));
            Assert.Contains("<p>Loading</p>", await RenderAsync(renderer, build, "Lazy"));
        }
    }

    /// <summary>Gives what a function in a package answers when a page calls it.</summary>
    private async Task<string> AnswersAsync()
    {
        Write("Pages/Index.tsx", "import answers from '@pageside/answers'\nexport default () => <p dangerouslySetInnerHTML={{ __html: answers() }} />");
        var build = await new ClientBuilder(App, isDevelopment: false).BuildAsync();
        using var renderer = new PageRenderer(Options.Create(new JavaScriptOptions()), NullLogger<PageRenderer>.Instance);
        var html = await RenderAsync(renderer, build, "Index");
        return html[(html.IndexOf("<p>", StringComparison.Ordinal) + 3)..html.LastIndexOf("</p>", StringComparison.Ordinal)];
    }

    private static async Task<string> RenderAsync(PageRenderer renderer, ClientBuild build, string page) =>
        (await renderer.RenderAsync(build.Server, page, "{}", "en", TestContext.Current.CancellationToken)).Html;
}
