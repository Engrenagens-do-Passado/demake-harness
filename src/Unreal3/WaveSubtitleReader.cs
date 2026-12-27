namespace helengine.demake.unreal3;

/// @brief Reads tagged subtitle structures from sound waves without opening the audio payload or assuming playback rules.
public static class WaveSubtitleReader {
    /// @brief Verify export identity and use the caller's explicit property prefix for the selected package variant.
    public static WaveSubtitles Read(PropertyPackage package, int exportId, int propertyOffset) {
        ArgumentNullException.ThrowIfNull(package);
        if (exportId < 1 || exportId > package.Table.Exports.Length ||
            package.Table.Exports[exportId - 1].Kind != "SoundNodeWave") {
            throw new InvalidDataException("Expected a SoundNodeWave export.");
        }
        TaggedProperties wave = package.ReadTagged(exportId, propertyOffset);
        PropertyTag? suppression = Field(wave, "bSuppressSubtitles", "BoolProperty");
        PropertyTag? localized = Field(wave, "LocalizedSubtitles", "ArrayProperty");
        LocalizedSubtitleTrack[]? tracks = null;
        if (localized != null) {
            TaggedProperties[] languages = Rows(package, exportId, localized);
            tracks = new LocalizedSubtitleTrack[languages.Length];
            for (int index = 0; index < languages.Length; index++) {
                TaggedProperties language = languages[index];
                tracks[index] = new LocalizedSubtitleTrack(
                    StringField(package, exportId, language, "LanguageExt"), Cues(package, exportId, language));
            }
        }
        return new WaveSubtitles(Seconds(wave, "Duration"), (bool?)suppression?.Value,
            Cues(package, exportId, wave), tracks);
    }

    /// @brief Reject conflicting or mis-typed scalar properties, including unexpected static array indices.
    private static PropertyTag? Field(TaggedProperties properties, string name, string type) {
        PropertyTag? match = null;
        foreach (PropertyTag tag in properties.Items) {
            if (tag.Name.Text != name) continue;
            if (match != null || tag.ArrayIndex != 0 || tag.Type.Text != type) {
                throw new InvalidDataException($"Invalid or duplicate subtitle field {name} at {tag.Offset}.");
            }
            match = tag;
        }
        return match;
    }

    /// @brief Preserve a missing native time and reject invalid numbers before JSON serialization.
    private static double? Seconds(TaggedProperties properties, string name) {
        PropertyTag? field = Field(properties, name, "FloatProperty");
        if (field == null) return null;
        if (field.Value is not float value || !float.IsFinite(value) || value < 0) {
            throw new InvalidDataException($"Invalid {name} at {field.Offset}.");
        }
        return value;
    }

    /// @brief Decode only serialized FStrings tied to the current export, preserving empty strings.
    private static string? StringField(PropertyPackage package, int id, TaggedProperties row, string name) {
        PropertyTag? field = Field(row, name, "StrProperty");
        return field == null ? null : TaggedPropertyValueReader.ReadString(package, id, field);
    }

    /// @brief Require bounded tagged rows and full consumption of the selected array.
    private static TaggedProperties[] Rows(PropertyPackage package, int id, PropertyTag array) {
        return TaggedPropertyValueReader.ReadTaggedStructArray(
            package, id, array, TaggedStructInterpretation.ConfirmedTaggedProperties);
    }

    /// @brief Read the same cue format on a wave or inside a language entry, preserving the native order.
    private static SubtitleCue[]? Cues(PropertyPackage package, int id, TaggedProperties owner) {
        PropertyTag? array = Field(owner, "Subtitles", "ArrayProperty");
        if (array == null) return null;
        TaggedProperties[] rows = Rows(package, id, array);
        SubtitleCue[] cues = new SubtitleCue[rows.Length];
        for (int index = 0; index < rows.Length; index++) {
            TaggedProperties row = rows[index];
            cues[index] = new SubtitleCue(StringField(package, id, row, "Text"), Seconds(row, "Time"));
        }
        return cues;
    }
}
