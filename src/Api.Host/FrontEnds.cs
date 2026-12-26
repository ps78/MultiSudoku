using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

namespace SudokuLib.Api.Host;

/// <summary>
/// Serves the two built front ends from this host, one per hostname.
/// <para>
/// Same origin as the API, and that is the whole reason for doing it here rather than putting an
/// nginx beside it. The session is a cookie; a cookie is scoped to an origin; and an app served from
/// somewhere else would need CORS with credentials, a third-party cookie, and a service worker whose
/// scope does not cover the thing it is caching. Serving the files from the process that answers
/// <c>/api</c> makes all three questions go away.
/// </para>
/// <para>
/// Two hostnames rather than two paths, which is the one place this departs from the plan it came
/// from. A Cloudflare Access application is defined per hostname and path, and it can only match a
/// path — not a method — so <c>/builder</c> plus a shared <c>/api</c> would leave every admin
/// endpoint outside the application that is supposed to be protecting it: <c>GET /api/collections</c>
/// is a player reading a list and <c>POST /api/collections</c> is an administrator writing one, and
/// no edge rule can tell them apart. Giving the builder its own hostname puts the UI <i>and</i> the
/// API calls it makes inside one Access application, which is also what gives a service token
/// somewhere to work. The host still checks every assertion itself; this is what makes the edge
/// check real rather than decorative.
/// </para>
/// <para>
/// Nothing here runs on a development machine: there is no <c>wwwroot</c> in the build output, the
/// two Vite dev servers serve the apps instead, and this quietly does nothing.
/// </para>
/// </summary>
public static class FrontEnds
{
    #region Fields

    /// <summary>Where each app lands in the image. See the node stage of the Dockerfile.</summary>
    private const string _playerPrefix = "/player";
    private const string _builderPrefix = "/builder";

    /// <summary>Where the player app carries the browser's solver. See <c>scripts/build-engine.ps1</c>.</summary>
    private const string _engineFolder = "/engine";

    /// <summary>Marks a request that was pointed at a file's Brotli copy.</summary>
    private static readonly object _brotli = new();

    #endregion
    #region Public properties and methods

    /// <summary>
    /// Puts the built apps in front of the API, when there are any.
    /// <para>
    /// Before routing, because a file is not an endpoint and there is nothing to gate: what is being
    /// served is the same JavaScript to everybody, and everything it then asks for goes through the
    /// gate like any other request.
    /// </para>
    /// </summary>
    public static WebApplication UseFrontEnds(this WebApplication app)
    {
        string root = Root(app);

        var player = Directory.Exists(Path.Combine(root, "player"))
            ? new PhysicalFileProvider(Path.Combine(root, "player"))
            : null;

        var builder = Directory.Exists(Path.Combine(root, "builder"))
            ? new PhysicalFileProvider(Path.Combine(root, "builder"))
            : null;

        if (player is null && builder is null)
        {
            app.Logger.LogInformation("No built front ends in {Root}; serving the API only. That is " +
                                      "the normal shape on a development machine, where the Vite dev " +
                                      "servers serve the two apps.", root);

            return app;
        }

        string? builderHost = app.Configuration["Ui:BuilderHost"];

        ReportHosts(app, player, builder, builderHost);

        // One rewrite, applied to everything that is not the API, and applied unconditionally so
        // there is no second case to get wrong. A request to the builder's hostname becomes a
        // request under /builder and everything else becomes one under /player, which means a
        // request that arrives at the player's hostname asking for /builder/index.html is looking
        // for /player/builder/index.html and finds nothing. The apps are built with a base of "/"
        // and never see any of this.
        app.Use((context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/api"))
                context.Request.Path = Prefix(context, builderHost) + context.Request.Path;

            return next(context);
        });

        Serve(app, player, _playerPrefix);
        Serve(app, builder, _builderPrefix);

        return app;
    }

    /// <summary>
    /// Answers a path that matched no file with the app's <c>index.html</c>, which is what makes a
    /// deep link into a single-page app work when it is typed rather than navigated to.
    /// <para>
    /// An endpoint rather than middleware, so it runs last: everything real — a file, an api route
    /// — has already had its chance by the time this is reached.
    /// </para>
    /// </summary>
    public static WebApplication MapFrontEndFallbacks(this WebApplication app)
    {
        string root = Root(app);

        MapIndex(app, root, "player", _playerPrefix);
        MapIndex(app, root, "builder", _builderPrefix);

        return app;
    }

    #endregion
    #region Private and protected members

    private static string Prefix(HttpContext context, string? builderHost) =>
        builderHost is { Length: > 0 } &&
        string.Equals(context.Request.Host.Host, builderHost, StringComparison.OrdinalIgnoreCase)
            ? _builderPrefix
            : _playerPrefix;

    /// <summary>
    /// Where the built apps are: <c>wwwroot</c> beside the host, or <c>Ui:Root</c> when set — which
    /// only the tests do, to serve a front end of their own making.
    /// </summary>
    private static string Root(WebApplication app) =>
        app.Configuration["Ui:Root"] is { Length: > 0 } configured
            ? configured
            : Path.Combine(app.Environment.ContentRootPath, "wwwroot");

    private static void Serve(WebApplication app, IFileProvider? files, string prefix)
    {
        if (files is null)
            return;

        // The player's solver (public/engine in the app, src/Wasm in this repository) is megabytes
        // of WebAssembly, and the publish that made it wrote a Brotli copy beside every file — a
        // third of the size, and on a phone over the tunnel the difference between a solver that is
        // ready by the first Hint and one that is not. Static files will not pick those copies by
        // itself, so a request for an engine file from a browser that takes Brotli is pointed at the
        // copy here, and marked so the response says what it is.
        app.Use((context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments(prefix + _engineFolder, out var rest))
                return next(context);

            // A copy asked for by its own name would go out typed as what it decompresses to and
            // without the header that says it is compressed, which is a file no browser can read.
            if (rest.Value?.EndsWith(".br", StringComparison.Ordinal) == true)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return Task.CompletedTask;
            }

            if (AcceptsBrotli(context.Request) && files.GetFileInfo($"{_engineFolder}{rest}.br").Exists)
            {
                context.Request.Path += ".br";
                context.Items[_brotli] = true;
            }

            return next(context);
        });

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            RequestPath = prefix,
            ContentTypeProvider = new PrecompressedContentTypes(),
            OnPrepareResponse = served =>
            {
                var response = served.Context.Response;

                if (served.Context.Items.ContainsKey(_brotli))
                {
                    response.Headers.ContentEncoding = "br";
                    response.Headers.Vary = "Accept-Encoding";
                }

                response.Headers.CacheControl = IsFingerprinted(served.Context.Request.Path.Value ?? "")
                    ? "public, max-age=31536000, immutable"
                    : "no-cache";
            }
        });
    }

    /// <summary>
    /// Whether a file's name changes whenever its content does, so that it may be kept for a year.
    /// <para>
    /// Vite fingerprints everything under <c>/assets</c>; the .NET publish fingerprints everything in
    /// the engine's <c>_framework</c> except <c>dotnet.js</c>, which names all the others and is
    /// therefore the engine's index.html. Everything else — index.html above all — must not be
    /// kept, or a deploy is invisible until somebody clears their cache. The default is no caching
    /// at all, which is why this is here.
    /// </para>
    /// </summary>
    private static bool IsFingerprinted(string path) =>
        path.Contains("/assets/") ||
        (path.Contains($"{_engineFolder}/_framework/") &&
         !path.EndsWith("/dotnet.js", StringComparison.Ordinal) &&
         !path.EndsWith("/dotnet.js.br", StringComparison.Ordinal));

    private static bool AcceptsBrotli(HttpRequest request) =>
        request.Headers.AcceptEncoding.Any(value =>
            value?.Split(',').Any(part => part.Split(';')[0].Trim() == "br") == true);

    /// <summary>
    /// The usual types, and a precompressed copy typed as what it decompresses to: <c>x.wasm.br</c>
    /// is <c>application/wasm</c> sent with <c>Content-Encoding: br</c>. A <c>.br</c> asked for by
    /// name is still unknown and not served.
    /// </summary>
    private sealed class PrecompressedContentTypes : IContentTypeProvider
    {
        private readonly FileExtensionContentTypeProvider _types = new();

        public bool TryGetContentType(string subpath, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out string contentType) =>
            _types.TryGetContentType(
                subpath.EndsWith(".br", StringComparison.Ordinal) ? subpath[..^3] : subpath, out contentType);
    }

    private static void MapIndex(WebApplication app, string root, string folder, string prefix)
    {
        string index = Path.Combine(root, folder, "index.html");

        if (!File.Exists(index))
            return;

        app.MapFallback($"{prefix}/{{*path}}", (HttpContext context, string? path) =>
        {
            // A file that is missing from /assets is missing, and saying so is the whole value of
            // the answer. Without this it would be answered with the page itself — 200, text/html,
            // and a browser reporting that a script started with a less-than sign. The case is real:
            // a cached index.html outlives a deploy that renamed every fingerprinted file.
            if (path is not null && (path.StartsWith("assets/", StringComparison.Ordinal) ||
                                     path.StartsWith("engine/", StringComparison.Ordinal)))
                return Results.NotFound();

            // The one file that must not be cached, so that a deploy is visible on the next reload
            // rather than whenever a browser happens to give up on what it has. The assets it names
            // are fingerprinted and cached for a year, which is what makes this cheap.
            context.Response.Headers.CacheControl = "no-cache";

            return Results.File(index, "text/html");
        });
    }

    private static void ReportHosts(
        WebApplication app, IFileProvider? player, IFileProvider? builder, string? builderHost)
    {
        if (builder is not null && builderHost is not { Length: > 0 })
            app.Logger.LogWarning("The builder is in this image but Ui:BuilderHost is not set, so " +
                                  "nothing will ever be served it: every hostname resolves to the " +
                                  "player app. Set it to the hostname the Access application covers.");

        app.Logger.LogInformation("Serving the {Apps} front end(s). Builder hostname: {Host}.",
            string.Join(" and ", new[]
            {
                player is null ? null : "player",
                builder is null ? null : "builder"
            }.Where(name => name is not null)),
            builderHost is { Length: > 0 } ? builderHost : "(none configured)");
    }

    #endregion
}
