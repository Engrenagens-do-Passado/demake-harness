namespace helengine.demake.unreal3;

/// @brief One serialized cue in array order. Missing fields are distinct from empty text and a zero offset.
/// @param Text Native wording, including control markers and original line breaks.
/// @param TimeSeconds Explicit relative start in seconds. No end time is inferred.
public sealed record SubtitleCue(string? Text, double? TimeSeconds);
