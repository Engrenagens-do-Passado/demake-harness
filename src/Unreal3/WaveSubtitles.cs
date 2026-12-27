namespace helengine.demake.unreal3;

/// @brief Authored metadata on one SoundNodeWave export. Absent properties remain distinct from explicit values.
/// @param DurationSeconds Audio duration, independent of subtitle timing.
/// @param SuppressSubtitles Native suppression flag when present. The reader preserves even suppressed text.
/// @param Subtitles Direct cue array without an assumed language.
/// @param LocalizedSubtitles Separate language variants, including empty tracks and repeated keys.
public sealed record WaveSubtitles(double? DurationSeconds, bool? SuppressSubtitles,
                                   SubtitleCue[]? Subtitles, LocalizedSubtitleTrack[]? LocalizedSubtitles);
