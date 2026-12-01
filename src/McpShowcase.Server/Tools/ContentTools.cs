using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpShowcase.Server.Tools;

/// <summary>One tool per content block type defined by the spec.</summary>
[McpServerToolType]
public sealed class ContentTools
{
    [McpServerTool(Name = "get_image", Title = "Get image", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns a small PNG image content block (an 8x8 red square).")]
    public static ContentBlock[] GetImage() =>
    [
        new TextContentBlock { Text = "An 8x8 red square:" },
        ImageContentBlock.FromBytes(SamplePng, "image/png"),
    ];

    [McpServerTool(Name = "get_audio", Title = "Get audio", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns a short WAV audio content block (a 440 Hz tone).")]
    public static ContentBlock GetAudio() => AudioContentBlock.FromBytes(CreateToneWav(), "audio/wav");

    [McpServerTool(Name = "get_resource_link", Title = "Get resource link", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns a resource_link that points at the showcase://about resource.")]
    public static ContentBlock GetResourceLink() => new ResourceLinkBlock
    {
        Uri = "showcase://about",
        Name = "about",
        Title = "About this server",
        Description = "Read with resources/read.",
        MimeType = "text/plain",
    };

    [McpServerTool(Name = "get_embedded_resource", Title = "Get embedded resource", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Returns embedded text and binary resources inline.")]
    public static ContentBlock[] GetEmbeddedResource() =>
    [
        new EmbeddedResourceBlock
        {
            Resource = new TextResourceContents { Uri = "showcase://embedded/readme.md", MimeType = "text/markdown", Text = "# Embedded\nThis text travelled inside the tool result." },
        },
        new EmbeddedResourceBlock
        {
            Resource = BlobResourceContents.FromBytes(SamplePng, "showcase://embedded/square.png", "image/png"),
        },
    ];

    internal static readonly byte[] SamplePng = CreatePng();

    private static byte[] CreatePng()
    {
        const int size = 8;
        var raw = new byte[size * (1 + size * 3)];
        for (var y = 0; y < size; y++)
        {
            var row = y * (1 + size * 3);
            for (var x = 0; x < size; x++)
            {
                raw[row + 1 + x * 3] = 0xFF;
            }
        }

        using var png = new MemoryStream();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        WriteChunk(png, "IHDR", [0, 0, 0, size, 0, 0, 0, size, 8, 2, 0, 0, 0]);
        using (var idat = new MemoryStream())
        {
            using (var z = new System.IO.Compression.ZLibStream(idat, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
            {
                z.Write(raw);
            }

            WriteChunk(png, "IDAT", idat.ToArray());
        }

        WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var typeAndData = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(typeAndData);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(len, Crc32(typeAndData));
        s.Write(len);
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
            }
        }

        return ~crc;
    }

    private static byte[] CreateToneWav()
    {
        const int sampleRate = 8000;
        const int samples = sampleRate / 4;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8);
        w.Write(36 + samples * 2);
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(sampleRate);
        w.Write(sampleRate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(samples * 2);
        for (var i = 0; i < samples; i++)
        {
            w.Write((short)(Math.Sin(2 * Math.PI * 440 * i / sampleRate) * short.MaxValue * 0.3));
        }

        w.Flush();
        return ms.ToArray();
    }
}
