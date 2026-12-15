# Junaid.GoogleGemini.Net demo

A static Blazor WebAssembly app that lets a visitor try the main features of
`Junaid.GoogleGemini.Net`. The app has no server. Each visitor types their own Gemini API key. The
key stays in the browser, in memory.

Live site: https://jaslam94.github.io/Junaid.GoogleGemini.Net/demo/

Docs site: https://jaslam94.github.io/Junaid.GoogleGemini.Net/

## What it is

- A Blazor WebAssembly app on .NET 10. It calls Google's Gemini API straight from the browser.
- The library comes from NuGet: `Junaid.GoogleGemini.Net` 6.13.3 and
  `Junaid.GoogleGemini.Net.Extensions.AI` 6.4.0.
- No third-party scripts, fonts or CDNs. Bootstrap is bundled locally.
- No analytics. The site stores and logs nothing.

## Run it locally

Run this from the repository root:

```powershell
dotnet run --project samples/GeminiDemo
```

Open the URL that the command prints. Paste a key from
[Google AI Studio](https://aistudio.google.com/app/apikey) in the top bar. The default model is
`gemini-3.5-flash-lite`.

A Release publish works too:

```powershell
dotnet publish samples/GeminiDemo -c Release -o out
```

Serve `out/wwwroot` with a static server that sends `application/wasm` for `.wasm` files.

## How the key is handled

- The key is typed into the page. It is stored in memory only.
- The app does not use local storage, session storage, cookies, the URL or configuration files.
- A reload loses the key.
- The app redacts the key from every message it shows.
- Requests go from the browser to `generativelanguage.googleapis.com`.

Never paste a key into a site you do not trust. A key in a browser page can be read by anything that
runs in that page.

## Cost and the spending limit

Some pages need a key from a project with billing. Those pages show a `Paid key needed` badge and
ask for a confirm click before they run. They cost real money.

The Settings page has a daily limit, default $1.00, and a fixed per-request ceiling of $0.25. The
library enforces both. The limit counts only calls made from this tab. It resets on reload. It does
not protect your Google account or your billing account.

## Content Security Policy

`samples/GeminiDemo/wwwroot/index.html` sets a CSP meta tag:

- `default-src 'self'`
- `connect-src 'self' https://generativelanguage.googleapis.com`
- `img-src 'self' blob: data:`
- `media-src 'self' blob:`
- `script-src 'self' 'wasm-unsafe-eval' 'unsafe-inline'`
- `style-src 'self'`
- `font-src 'self'`
- `object-src 'none'`
- `base-uri 'self'`
- `form-action 'self'`

The page was tested with this policy on. Relaxations and the reason for each:

- `script-src` also allows `'unsafe-inline'`. Blazor writes the import map as an inline script in
  `index.html`, and the module loader needs it. Without that keyword the browser blocks the import
  map and the app does not boot. A hash would change on every publish, so it is not practical here.
  The deep-link restore script in `index.html` relies on the same keyword.

No other directive was relaxed. `style-src 'self'` is enough because the pages do not use inline
style attributes.

## Deploy

The repository's Docs workflow (`.github/workflows/docs.yml`) builds the demo and the DocFX site
into one GitHub Pages site:

1. It publishes the demo to `demo-out`.
2. It removes every `.br` and `.gz` file from the publish folder, so no stale `index.html` with the
   old base href is served.
3. It rewrites `<base href="/" />` to `<base href="/Junaid.GoogleGemini.Net/demo/" />` and checks
   that the rewrite matched.
4. It copies the output to `docs/_site/demo/`, copies `docs/404.html` to the site root, and adds
   `.nojekyll`.

The live site is https://jaslam94.github.io/Junaid.GoogleGemini.Net/demo/

Deep links work through `docs/404.html`. GitHub Pages serves that file for any missing path. When
the path is under `/Junaid.GoogleGemini.Net/demo/`, it rewrites the URL to a query string and loads
the demo. The demo's `index.html` restores the real path before Blazor starts, using the
spa-github-pages technique. The restore script does nothing for the other paths of the site.

The workflow needs no secret. It uses the built-in `GITHUB_TOKEN` with the Pages permissions.

## Pages

Home, Settings, Generate, Streaming, Chat, Vision, Typed output, Text to speech, Speech to text,
Embeddings, Files, Tokens, Models and safety, Functions, Telemetry, Paid features, Batch, About.

Each feature page shows a tier badge. Each page that makes a call shows a shared result panel with
the output, the latency, the token counts that the response reports, the library's estimated cost
when the call is priced, and the raw response JSON.

## License

MIT. See the repository root `LICENSE`.
