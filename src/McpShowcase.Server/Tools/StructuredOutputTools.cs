using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Tools;

/// <summary>Returns a typed object; the SDK publishes an outputSchema and fills structuredContent.</summary>
[McpServerToolType]
public sealed class StructuredOutputTools
{
    [McpServerTool(Name = "get_weather", Title = "Get weather (synthetic)", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns a synthetic weather report as structured content.")]
    public static WeatherReport GetWeather([Description("City name.")] string city)
    {
        var seed = city.Aggregate(17, (acc, c) => unchecked(acc * 31 + char.ToLowerInvariant(c)));
        var rng = new Random(seed);
        return new WeatherReport(city, rng.Next(-10, 36), Conditions[rng.Next(Conditions.Length)]);
    }

    private static readonly string[] Conditions = ["sunny", "cloudy", "rain", "snow", "windy"];
}

public sealed record WeatherReport(
    [property: Description("City the report is for.")] string City,
    [property: Description("Temperature in degrees Celsius.")] int TemperatureC,
    [property: Description("Short description of conditions.")] string Conditions);
