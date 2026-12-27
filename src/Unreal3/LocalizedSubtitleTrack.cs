namespace helengine.demake.unreal3;

/// @brief A localized array entry retains the package's language extension without translating it to a locale.
/// @param LanguageExt Native language key when serialized. Never inferred from array position.
/// @param Subtitles Cue array in source order, absent if the entry contains no array property.
public sealed record LocalizedSubtitleTrack(string? LanguageExt, SubtitleCue[]? Subtitles);
