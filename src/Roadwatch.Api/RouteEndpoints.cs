using System.Text.Json.Nodes;
using Roadwatch.Core.Postcodes;
using Roadwatch.Data;

namespace Roadwatch.Api;

/// <summary>A point as [longitude, latitude].</summary>
public sealed record PlanRequest(double[][] Points);

public sealed record SaveRouteRequest(double[][] Points, string? Name);

public sealed record PostcodeRequest(string? Postcode);

/// <summary>
/// Drawing, saving and reading routes. There are no accounts: a saved route is reached with its secret token, sent
/// in the <c>Route-Token</c> header. The web app keeps the token in the URL fragment (<c>/#route=…</c>), which
/// browsers never send to a server, so tokens stay out of request logs, traces and referrers (ADR 0008).
/// </summary>
internal static class RouteEndpoints
{
    public const string TokenHeader = "Route-Token";

    public static void MapRouteEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/plans", async (PlanRequest body, Router router, CancellationToken ct) =>
            {
                if (Points(body.Points) is not { } points) return BadPoints();
                try
                {
                    var plan = await router.PlanAsync(points, ct);
                    return Results.Text(new JsonObject
                    {
                        ["line"] = JsonNode.Parse(plan.GeoJson),
                        ["lengthM"] = Math.Round(plan.LengthM),
                        ["durationS"] = Math.Round(plan.Seconds),
                    }.ToJsonString(), "application/json");
                }
                catch (RoutingException e)
                {
                    return Unroutable(e);
                }
            })
           .RequireRateLimiting("plan")
           .WithSummary("Plan a route along roads through points ([lon, lat], in order) without saving it.");

        // POST, not GET: a postcode is usually someone's home or work, so it stays out of URLs and request logs.
        api.MapPost("/postcodes", async (PostcodeRequest body, Postcodes postcodes, HttpContext http, CancellationToken ct) =>
            {
                http.Response.Headers.CacheControl = "no-store";
                if (Postcode.Normalise(body.Postcode) is null)
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["postcode"] = ["Enter a full postcode, like PO30 1AE."] });
                return await postcodes.FindAsync(body.Postcode!, ct) is { } place
                    ? Results.Ok(new { place.Postcode, Point = new[] { place.Point.Lon, place.Point.Lat } })
                    : Results.NotFound();
            })
           .RequireRateLimiting("plan")
           .WithSummary("Where a postcode is ([lon, lat] of its centre), to start or end a route there. 404 if we don't have it.");

        api.MapPost("/routes", async (SaveRouteRequest body, Router router, RouteStore store, CancellationToken ct) =>
            {
                if (Points(body.Points) is not { } points) return BadPoints();
                try
                {
                    // Planned again here rather than trusting a line from the browser.
                    var plan = await router.PlanAsync(points, ct);
                    var token = await store.CreateAsync(body.Name, points, plan, ct);
                    var view = (await store.GetAsync(token, ct))!;
                    var json = ToJson(view);
                    json["token"] = token;
                    return Results.Text(json.ToJsonString(), "application/json", statusCode: StatusCodes.Status201Created);
                }
                catch (RoutingException e)
                {
                    return Unroutable(e);
                }
            })
           .RequireRateLimiting("save")
           .WithSummary("Save a route. The response's token is the only way back to it: keep it secret.");

        var route = api.MapGroup("/route").AddEndpointFilter(async (ctx, next) =>
        {
            ctx.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(ctx);
        });

        route.MapGet("/", async (HttpRequest req, RouteStore store, CancellationToken ct) =>
                await store.GetAsync(Token(req), ct) is { } view
                    ? Results.Text(ToJson(view).ToJsonString(), "application/json")
                    : Results.NotFound())
             .WithSummary("The saved route for the Route-Token header.");

        route.MapDelete("/", async (HttpRequest req, RouteStore store, CancellationToken ct) =>
                await store.DeleteAsync(Token(req), ct) switch
                {
                    DeleteResult.Deleted => Results.NoContent(),
                    DeleteResult.Protected => Results.Problem("The demo route can't be deleted.", statusCode: StatusCodes.Status403Forbidden),
                    _ => Results.NotFound(),
                })
             .WithSummary("Delete the route for the Route-Token header, for good.");

        route.MapGet("/works", async (HttpRequest req, DateOnly? date, RouteStore store, WorkQueries q, TimeProvider clock, CancellationToken ct) =>
                await store.IdAsync(Token(req), ct) is { } id
                    ? Responses.FeatureCollection(await q.OnDayAsync(new Area.Route(id), date ?? Responses.UkToday(clock), 1000, ct))
                    : Results.NotFound())
             .WithSummary("Works on the route on a UK day (default today), as GeoJSON, each with how far along the route it is (alongM).");

        route.MapGet("/days", async (HttpRequest req, DateOnly? from, int? days, RouteStore store, WorkQueries q, TimeProvider clock, CancellationToken ct) =>
            {
                var n = days ?? 14;
                if (n is < 1 or > WorkQueries.MaxDays) return Responses.BadDays();
                if (await store.IdAsync(Token(req), ct) is not { } id) return Results.NotFound();
                var start = from ?? Responses.UkToday(clock);
                return Results.Ok(Responses.Days(await q.DaysAsync(new Area.Route(id), start, start.AddDays(n - 1), ct)));
            })
             .WithSummary("For each UK day from a date (default today), how many works are on the route, by worst impact.");
    }

    private static string Token(HttpRequest req) => req.Headers[TokenHeader].ToString();

    private static LonLat[]? Points(double[][]? raw) =>
        raw is { Length: >= 2 and <= Router.MaxPoints } && raw.All(p => p is { Length: 2 } && double.IsFinite(p[0]) && double.IsFinite(p[1]))
            ? [.. raw.Select(p => new LonLat(p[0], p[1]))]
            : null;

    private static IResult BadPoints() => Results.ValidationProblem(new Dictionary<string, string[]>
    {
        ["points"] = [$"Between 2 and {Router.MaxPoints} points, each [longitude, latitude]."],
    });

    private static IResult Unroutable(RoutingException e) =>
        Results.Problem(e.Message, statusCode: StatusCodes.Status422UnprocessableEntity, title: "Can't plan that route");

    private static JsonObject ToJson(RouteView v) => new()
    {
        ["name"] = v.Name,
        ["isDemo"] = v.IsDemo,
        ["lengthM"] = Math.Round(v.LengthM),
        ["durationS"] = Math.Round(v.DurationS),
        ["bufferM"] = v.BufferM,
        ["createdAt"] = v.CreatedAt,
        ["waypoints"] = new JsonArray([.. v.Waypoints.Select(p => (JsonNode)new JsonArray(p.Lon, p.Lat))]),
        ["line"] = JsonNode.Parse(v.LineGeoJson),
        ["corridor"] = JsonNode.Parse(v.CorridorGeoJson),
    };
}
