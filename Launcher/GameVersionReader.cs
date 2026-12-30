using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace CellToSingularityLauncher;

internal static partial class GameVersionReader
{
    [GeneratedRegex(@"^[0-9]{2,3}\.[0-9]{1,3}(\.[0-9]{1,4})?$")]
    private static partial Regex GameVersion();

    public static string? TryRead(string gameExePath, out string error)
    {
        error = "";
        string path = Path.Combine(Path.GetDirectoryName(gameExePath) ?? "",
            "CellToSingularity_Data", "globalgamemanagers");
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var data = new byte[stream.Length];
            stream.ReadExactly(data);
            string? version = Find(data);
            if (version == null) error = "No hay una versión del juego reconocible en " + path;
            return version;
        }
        catch (Exception ex)
        {
            error = "No se pudo leer " + path + ": " + ex.Message;
            return null;
        }
    }

    internal static string? Find(ReadOnlySpan<byte> data)
    {
        for (int i = 0; i + 4 <= data.Length; i += 4)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(data[i..]);
            if (length is < 4 or > 12 || i + 4 + length > data.Length) continue;
            string text = Encoding.ASCII.GetString(data.Slice(i + 4, length));
            if (GameVersion().IsMatch(text)) return text;
        }
        return null;
    }
}
