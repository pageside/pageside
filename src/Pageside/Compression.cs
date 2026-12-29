using System.IO.Compression;

namespace Pageside;

/// <summary>
/// A way to make a file smaller on its way to the browser. Pageside.Build has this file too, and makes the files of the pages in React
/// smaller when the app is published.
/// </summary>
/// <param name="Name">What HTTP calls it.</param>
/// <param name="Extension">What the name of a file that has been made smaller ends with.</param>
/// <param name="Open">Makes what is written to it smaller.</param>
internal sealed record Compression(string Name, string Extension, Func<Stream, Stream> Open)
{
    public static readonly Compression Brotli = new("br", ".br", to => new BrotliStream(to, CompressionLevel.SmallestSize));

    /// <summary>Browsers only know Brotli over HTTPS.</summary>
    public static readonly Compression GZip = new("gzip", ".gz", to => new GZipStream(to, CompressionLevel.SmallestSize));

    /// <summary>The one that makes files smallest is first.</summary>
    public static readonly Compression[] All = [Brotli, GZip];

    public byte[] Compress(byte[] content)
    {
        using var result = new MemoryStream();
        using (var stream = Open(result))
        {
            stream.Write(content);
        }

        return result.ToArray();
    }
}
