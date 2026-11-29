using System.IO;
using System.IO.Compression;

namespace Nerdova.Blackbox.Core
{
    // Saved captures are gzip-compressed when Blackbox.CompressFiles is on. Loading checks for the gzip header, so plain and
    // compressed files both load. The in-memory buffer is never compressed.
    internal static class CaptureFiles
    {
        public static void Write(string path, byte[] data)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            if (!Blackbox.CompressFiles)
            {
                File.WriteAllBytes(path, data);
                return;
            }

            using var file = File.Create(path);
            using var gzip = new GZipStream(file, CompressionLevel.Optimal);
            gzip.Write(data, 0, data.Length);
        }

        public static byte[] Read(string path)
        {
            var data = File.ReadAllBytes(path);
            if (data.Length < 2 || data[0] != 0x1F || data[1] != 0x8B)
                return data;
            using var gzip = new GZipStream(new MemoryStream(data), CompressionMode.Decompress);
            using var plain = new MemoryStream();
            gzip.CopyTo(plain);
            return plain.ToArray();
        }
    }
}
