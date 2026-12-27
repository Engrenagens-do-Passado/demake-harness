using System.Globalization;
using System.Text;

namespace helengine.demake.unreal3;

/// @brief Inspect a UTF-8 timing sidecar without assigning a movie, language or playback clock.
/// @param Header Original scale declaration, including an optional zero extension.
/// @param Scale Positive first header field, retained without rescaling or rounding.
/// @param HasZeroMarker True for a separate two-field 0,0 preamble immediately after an extended header.
/// @param Intervals All positive intervals in file order, including overlaps and alternative keys.
public sealed record MovieSubtitleTrack(string Header, int Scale, bool HasZeroMarker, MovieSubtitleInterval[] Intervals) {
    /// @brief Read a complete timing file. Reject malformed keys, loading tips and reversed or empty intervals.
    public static MovieSubtitleTrack Read(ReadOnlySpan<byte> bytes) {
        if (bytes.StartsWith("\uFEFF"u8)) bytes = bytes[3..];
        using StringReader reader = new(new UTF8Encoding(false, true).GetString(bytes));
        string header = reader.ReadLine()?.Trim() ?? throw new InvalidDataException("Missing timing header.");
        string[] parts = header.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length > 2 || (parts.Length == 2 && parts[1] != "0") ||
            !Number(parts[0], out int scale) || scale == 0) {
            throw new InvalidDataException("Invalid timing header.");
        }
        bool marker = false;
        List<MovieSubtitleInterval> intervals = new();
        int line = 1;
        while (reader.ReadLine() is string raw) {
            line++;
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (line == 2 && parts.Length == 2 && raw.Trim() == "0,0") {
                marker = true;
                continue;
            }
            string[] fields = raw.Split(',', 4, StringSplitOptions.TrimEntries);
            if (fields.Length != 3 || !Number(fields[0], out int start) || !Number(fields[1], out int end) ||
                end <= start || fields[2].Length == 0 || fields[2].Any(char.IsControl)) {
                throw new InvalidDataException($"Invalid movie subtitle interval at line {line}.");
            }
            intervals.Add(new MovieSubtitleInterval(line, start, end, fields[2]));
        }
        if (intervals.Count == 0) throw new InvalidDataException("Missing movie subtitle intervals.");
        return new MovieSubtitleTrack(header, scale, marker, intervals.ToArray());
    }

    /// @brief Accept only nonnegative decimal integers with no locale-dependent punctuation.
    private static bool Number(string field, out int value) {
        return int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
