using System.Text;

namespace helengine.demake.windows;

/// <summary>Reads a GoldSrc or Source entity lump in file order, including duplicate event keys.
/// Quoted strings retain literal backslashes and byte values (Latin-1). Outputs stay inert.</summary>
internal static class BspEntities
{
    public static List<KeyValuePair<string,string>[]> Read(byte[] data, int offset, int length)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (offset < 0 || length < 0 || offset > data.Length - length)
            throw new InvalidDataException("Entity lump outside BSP.");

        int cursor = offset, end = offset + length;
        while (end > offset && data[end - 1] == 0) end--;
        if (data.AsSpan(offset, end - offset).Contains((byte)0))
            throw new InvalidDataException("Embedded NUL in BSP entity lump.");

        void SkipSpace()
        {
            while (cursor < end)
            {
                if (data[cursor] is 9 or 10 or 13 or 32) cursor++;
                else if (cursor + 1 < end && data[cursor] == '/' && data[cursor + 1] == '/')
                {
                    while (cursor < end && data[cursor] is not (10 or 13)) cursor++;
                }
                else break;
            }
        }

        string Quoted()
        {
            if (cursor == end || data[cursor] != '"')
                throw new InvalidDataException($"Expected quoted BSP entity field at {cursor}.");
            int start = ++cursor;
            while (cursor < end && data[cursor] != '"') cursor++;
            if (cursor == end) throw new InvalidDataException($"Unterminated BSP entity field at {start}.");
            return Encoding.Latin1.GetString(data, start, cursor++ - start);
        }

        var entities = new List<KeyValuePair<string,string>[]>();
        var fields = new List<KeyValuePair<string,string>>();
        SkipSpace();
        while (cursor < end)
        {
            if (data[cursor] != '{') throw new InvalidDataException($"Expected BSP entity at {cursor}.");
            cursor++;
            fields.Clear();
            SkipSpace();
            while (cursor < end && data[cursor] != '}')
            {
                string key = Quoted();
                SkipSpace();
                fields.Add(new(key, Quoted()));
                SkipSpace();
            }
            if (cursor == end) throw new InvalidDataException("Unterminated BSP entity.");
            cursor++;
            entities.Add(fields.ToArray());
            SkipSpace();
        }
        return entities;
    }
}
