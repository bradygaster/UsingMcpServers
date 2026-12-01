using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.AspNetCore.Authentication;
using ModelContextProtocol.Authentication;

namespace McpShowcase.Server.Authentication;

/// <summary>
/// Opt-in OAuth 2.1 protected-resource profile. When <c>Authentication:Enabled</c> is <c>true</c>, the MCP
/// endpoint requires a bearer token from a local development issuer, and unauthenticated requests get a
/// 401 whose <c>WWW-Authenticate</c> header points at the Protected Resource Metadata document (RFC 9728).
/// </summary>
public static class ShowcaseAuthentication
{
    public const string Section = "Authentication";
    public const string ToolsScope = "mcp:tools";

    public static bool IsEnabled(IConfiguration configuration) =>
        configuration.GetValue($"{Section}:Enabled", defaultValue: false);

    public static void AddShowcaseAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var settings = AuthenticationSettings.From(configuration);

        services
            .AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = McpAuthenticationDefaults.AuthenticationScheme;
            })
            .AddJwtBearer(options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = settings.Issuer,
                    ValidAudience = settings.Audience,
                    IssuerSigningKey = settings.SigningKey,
                    NameClaimType = "name",
                    RoleClaimType = "role",
                };
            })
            .AddMcp(options =>
            {
                options.ResourceMetadata = new ProtectedResourceMetadata
                {
                    Resource = settings.Audience,
                    AuthorizationServers = [settings.Issuer],
                    ScopesSupported = [ToolsScope],
                    ResourceName = "McpShowcase.Server",
                };
            });

        services.AddAuthorization();
    }

    /// <summary>Creates a token the local issuer accepts. For development and tests only.</summary>
    public static string MintDevelopmentToken(IConfiguration configuration, string subject = "showcase-user", TimeSpan? lifetime = null, params string[] roles)
    {
        var settings = AuthenticationSettings.From(configuration);
        var claims = new List<Claim> { new("sub", subject), new("name", subject), new("scope", ToolsScope) };
        claims.AddRange(roles.Select(role => new Claim("role", role)));
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow + (lifetime ?? TimeSpan.FromHours(1)),
            SigningCredentials = new SigningCredentials(settings.SigningKey, SecurityAlgorithms.HmacSha256),
        });
    }

    private sealed record AuthenticationSettings(string Issuer, string Audience, SymmetricSecurityKey SigningKey)
    {
        public static AuthenticationSettings From(IConfiguration configuration)
        {
            var section = configuration.GetSection(Section);
            var issuer = section["Issuer"] ?? throw Missing("Issuer");
            var audience = section["Audience"] ?? throw Missing("Audience");
            var key = section["SigningKey"] ?? throw Missing("SigningKey");
            if (Encoding.UTF8.GetByteCount(key) < 32)
            {
                throw new InvalidOperationException($"{Section}:SigningKey must be at least 32 bytes.");
            }

            return new(issuer, audience, new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)));
        }

        private static InvalidOperationException Missing(string name) =>
            new($"{Section}:Enabled is true but {Section}:{name} is not set. See docs/copilot-behavior/authorization.md.");
    }
}
