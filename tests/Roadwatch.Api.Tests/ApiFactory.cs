using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Roadwatch.Api.Tests;

/// <summary>
/// The real API on a test server, pointed at the test container. It serves a stand-in web app from a temporary
/// web root, so tests can tell the app's fallback page from an API 404.
/// </summary>
public sealed class ApiFactory(
    string connectionString, IReadOnlyDictionary<string, string>? settings = null, Action<IServiceCollection>? services = null)
    : WebApplicationFactory<Program>
{
    public const string WebAppMarker = "<!-- roadwatch test web app -->";

    private readonly DirectoryInfo _webRoot = Directory.CreateTempSubdirectory("roadwatch-web-");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        File.WriteAllText(Path.Combine(_webRoot.FullName, "index.html"), $"<!DOCTYPE html>{WebAppMarker}");
        builder.UseSetting("ConnectionStrings:roadwatch", connectionString);
        builder.UseWebRoot(_webRoot.FullName);
        foreach (var (key, value) in settings ?? new Dictionary<string, string>()) builder.UseSetting(key, value);
        if (services is not null) builder.ConfigureTestServices(services);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        _webRoot.Delete(recursive: true);
    }
}
