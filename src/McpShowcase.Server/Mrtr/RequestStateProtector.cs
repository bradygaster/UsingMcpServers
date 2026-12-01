using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace McpShowcase.Server.Mrtr;

/// <summary>What a multi-round tool carries between rounds inside <c>requestState</c>.</summary>
public sealed record MrtrState(int Step, Dictionary<string, string> Values);

/// <summary>
/// Protects MRTR <c>requestState</c>. The spec treats it as attacker-controlled input, so the payload is
/// HMAC-SHA256 signed and bound to the authenticated principal, the originating request (tool name plus
/// a digest of its arguments) and a short expiry. Anything that fails verification is rejected with a
/// JSON-RPC InvalidParams error. The payload is signed, not encrypted: never put secrets in it.
/// </summary>
public sealed class RequestStateProtector
{
    private readonly byte[] _key;
    private readonly TimeSpan _lifetime;
    private readonly TimeProvider _time;

    public RequestStateProtector(IConfiguration configuration, TimeProvider time)
    {
        // A per-process key is fine for one instance. Behind a load balancer, set Mrtr:StateKey (base64,
        // 32+ bytes) on every instance so any of them can verify state issued by another.
        _key = configuration["Mrtr:StateKey"] is { Length: > 0 } key ? Convert.FromBase64String(key) : RandomNumberGenerator.GetBytes(32);
        _lifetime = TimeSpan.FromSeconds(configuration.GetValue("Mrtr:StateLifetimeSeconds", 300));
        _time = time;
    }

    public string Protect(MrtrBinding binding, MrtrState state)
    {
        var envelope = new Envelope(binding.Principal, binding.Operation, binding.ArgumentsDigest, state.Step, state.Values,
            (_time.GetUtcNow() + _lifetime).ToUnixTimeSeconds());
        var payload = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonSerializerOptions.Web);
        return $"{Base64Url(payload)}.{Base64Url(HMACSHA256.HashData(_key, payload))}";
    }

    public MrtrState Unprotect(MrtrBinding binding, string requestState)
    {
        var parts = requestState.Split('.');
        byte[] payload, signature;
        try
        {
            if (parts.Length != 2)
            {
                throw new FormatException();
            }

            payload = FromBase64Url(parts[0]);
            signature = FromBase64Url(parts[1]);
        }
        catch (FormatException)
        {
            throw Reject("malformed");
        }

        if (!CryptographicOperations.FixedTimeEquals(signature, HMACSHA256.HashData(_key, payload)))
        {
            throw Reject("signature check failed");
        }

        var envelope = JsonSerializer.Deserialize<Envelope>(payload, JsonSerializerOptions.Web) ?? throw Reject("malformed");
        if (_time.GetUtcNow().ToUnixTimeSeconds() > envelope.ExpiresAt)
        {
            throw Reject("expired");
        }

        if (envelope.Principal != binding.Principal)
        {
            throw Reject("issued to a different principal");
        }

        if (envelope.Operation != binding.Operation || envelope.ArgumentsDigest != binding.ArgumentsDigest)
        {
            throw Reject("issued for a different request");
        }

        return new MrtrState(envelope.Step, envelope.Values);
    }

    private static McpProtocolException Reject(string reason) =>
        new($"Invalid requestState: {reason}. Start the request again without requestState.", McpErrorCode.InvalidParams);

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight(s.Length + ((4 - (s.Length % 4)) % 4), '='));
    }

    private sealed record Envelope(string Principal, string Operation, string ArgumentsDigest, int Step, Dictionary<string, string> Values, long ExpiresAt);
}

/// <summary>Identifies who sent a request and what it was, so state can't be replayed elsewhere.</summary>
public sealed record MrtrBinding(string Principal, string Operation, string ArgumentsDigest)
{
    public static MrtrBinding For(ClaimsPrincipal? user, CallToolRequestParams? request)
    {
        var principal = user?.FindFirst("sub")?.Value ?? user?.Identity?.Name ?? "anonymous";
        var arguments = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in request?.Arguments ?? new Dictionary<string, JsonElement>())
        {
            arguments[name] = value.GetRawText();
        }

        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(arguments)));
        return new MrtrBinding(principal, $"tools/call:{request?.Name}", digest);
    }
}
