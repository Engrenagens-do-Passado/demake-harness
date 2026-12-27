namespace helengine.demake.unreal3;

/// @brief A reference into a localization table, kept in the source clock and original file order.
/// @param Line One-based physical row for locating errors and repeated keys.
/// @param Start First native tick in the interval.
/// @param End Later boundary in native ticks. The host must verify its display convention.
/// @param Key Exact localization key after removing surrounding whitespace.
public sealed record MovieSubtitleInterval(int Line, int Start, int End, string Key);
