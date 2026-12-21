using System.Runtime.InteropServices;
using System.Text;

namespace ControllerMagic;

// Windows' list-of-strings format: UTF-16, a null after every entry and one more to end the list.
internal static class MultiString
{
    public static byte[] Encode(IReadOnlyList<string> entries)
    {
        var text = new StringBuilder();
        foreach (string entry in entries)
        {
            // An empty entry would end the list early and drop everything after it.
            ArgumentException.ThrowIfNullOrEmpty(entry, nameof(entries));
            text.Append(entry).Append('\0');
        }

        return Encoding.Unicode.GetBytes(text.Append('\0').ToString());
    }

    public static IReadOnlyList<string> Decode(ReadOnlySpan<byte> buffer) => Decode(MemoryMarshal.Cast<byte, char>(buffer));

    public static IReadOnlyList<string> Decode(ReadOnlySpan<char> text)
    {
        var entries = new List<string>();
        while (!text.IsEmpty)
        {
            int end = text.IndexOf('\0');
            var entry = end < 0 ? text : text[..end];
            if (entry.IsEmpty)
                break;

            entries.Add(entry.ToString());
            text = end < 0 ? default : text[(end + 1)..];
        }

        return entries;
    }
}
