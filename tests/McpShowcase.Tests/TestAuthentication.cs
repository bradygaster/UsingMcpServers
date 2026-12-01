using System.Net.Http.Headers;
using McpShowcase.Server.Authentication;
using Microsoft.Extensions.Configuration;

namespace McpShowcase.Tests;

/// <summary>Settings and tokens for the opt-in protected profile, using a synthetic local issuer.</summary>
internal static class TestAuthentication
{
    public static readonly (string Key, string Value)[] Settings =
    [
        ("Authentication:Enabled", "true"),
        ("Authentication:Issuer", "https://issuer.showcase.test/"),
        ("Authentication:Audience", "http://localhost/"),
        ("Authentication:SigningKey", "synthetic-test-signing-key-0123456789abcdef"),
    ];

    public static string MintToken(string subject = "showcase-user", params (string Key, string Value)[] overrides) =>
        MintToken(subject, [], overrides);

    public static string MintToken(string subject, string[] roles, params (string Key, string Value)[] overrides)
    {
        var settings = Settings.ToDictionary(s => s.Key, s => (string?)s.Value);
        foreach (var (key, value) in overrides)
        {
            settings[key] = value;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return ShowcaseAuthentication.MintDevelopmentToken(configuration, subject, lifetime: null, roles);
    }
}

/// <summary>Adds a fixed bearer token to every outgoing request.</summary>
internal sealed class BearerHandler(string token) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return base.SendAsync(request, cancellationToken);
    }
}
