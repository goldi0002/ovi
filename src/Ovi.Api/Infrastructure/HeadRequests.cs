namespace Ovi.Api.Infrastructure;

/// <summary>
/// Answers HEAD like GET without a body, for link checkers and preview tools that ask that way first. The routes are
/// mapped for GET only, so the request is handled as one; the redirects ask <see cref="IsHead"/> so that a HEAD never
/// counts as a click or uses one up. The API and sign-in keep refusing HEAD: nothing that checks links needs them.
/// </summary>
public static class HeadRequests
{
    private static readonly object Key = new();

    public static bool IsHead(HttpContext ctx) => ctx.Items.ContainsKey(Key);

    /// <summary>Must run before routing, which picks the endpoint by method.</summary>
    public static void UseOviHeadRequests(this WebApplication app) => app.Use(async (ctx, next) =>
    {
        if (!HttpMethods.IsHead(ctx.Request.Method) || ctx.Request.Path.StartsWithSegments("/api") || ctx.Request.Path.StartsWithSegments("/auth"))
        {
            await next(ctx);
            return;
        }

        var body = ctx.Response.Body;
        ctx.Items[Key] = true;
        ctx.Request.Method = HttpMethods.Get;
        ctx.Response.Body = Stream.Null;
        try
        {
            await next(ctx);
        }
        finally
        {
            ctx.Response.Body = body;
            ctx.Request.Method = HttpMethods.Head;
        }
    });
}
